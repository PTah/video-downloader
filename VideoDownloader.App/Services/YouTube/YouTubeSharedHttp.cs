using System;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using VideoDownloader.App.Services.Diagnostics;
using VideoDownloader.App.Services.Http;
using VideoDownloader.App.Services.Settings;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Single HttpClient + cookie jar for YouTube (Innertube, HTML key fetch, media GETs).
/// Recreated when the cookies file path changes.
/// </summary>
public static class YouTubeSharedHttp
{
    private static readonly object Sync = new();
    private static CookieContainer _cookies = new();
    private static HttpClient? _client;

    /// <summary>
    /// Used for <c>*.googlevideo.com</c> media GETs with <see cref="SocketsHttpHandler.AllowAutoRedirect"/> disabled so we can
    /// re-issue redirects manually with the same Referer / Innertube / Range headers. Auto-redirect often drops them and the target CDN returns 403.
    /// </summary>
    private static HttpClient? _googlevideoMediaClient;

    public static HttpClient Shared
    {
        get
        {
            lock (Sync)
            {
                return _client ??= CreateClient();
            }
        }
    }

    /// <summary>Innertube/HTML keep using <see cref="Shared"/>; media downloads use this client via <c>HlsHttp</c>.</summary>
    public static HttpClient GooglevideoMedia
    {
        get
        {
            lock (Sync)
            {
                return _googlevideoMediaClient ??= CreateGooglevideoMediaClient();
            }
        }
    }

    /// <summary>
    /// Applies timeout/retry settings and drops cached <see cref="HttpClient"/> instances so the next request
    /// builds handlers with updated <see cref="YouTubeHttpRuntimeConfig"/>.
    /// </summary>
    public static void ApplyUserSettings(UserSettings settings)
    {
        YouTubeHttpRuntimeConfig.Apply(settings);
        lock (Sync)
        {
            _client?.Dispose();
            _client = null;
            _googlevideoMediaClient?.Dispose();
            _googlevideoMediaClient = null;
        }
    }

    /// <summary>Netscape file only; does not merge the browser profile (for call sites without full <see cref="UserSettings"/>).</summary>
    public static void ApplyCookieFile(string? path) =>
        ApplyCookies(new UserSettings
        {
            YouTubeCookiesFilePath = path,
            BrowserProfileCookieImportEnabled = false
        });

    /// <summary>Builds the shared jar from the Netscape path and, when enabled in settings, the local Chrome/Edge profile (Windows).</summary>
    public static void ApplyCookies(UserSettings settings)
    {
        // Read the file and profile outside the lock: slow/UNC paths and SQLite must not block other threads on Shared.
        var jar = new CookieContainer();
        NetscapeCookieFile.AddFromNetscapeFile(jar, settings.YouTubeCookiesFilePath);
        if (settings.BrowserProfileCookieImportEnabled)
        {
            var r = ChromiumWindowsProfileCookieImporter.TryMergeInto(jar, settings);
            var line = r.CookiesAdded > 0
                ? $"Browser profile cookies: merged {r.CookiesAdded} row(s). {r.ErrorMessage ?? string.Empty}".Trim()
                : $"Browser profile cookies: {r.ErrorMessage ?? "no rows"}";
            AppSessionLog.Write("Cookies", line);
        }

        lock (Sync)
        {
            _client?.Dispose();
            _client = null;
            _googlevideoMediaClient?.Dispose();
            _googlevideoMediaClient = null;
            _cookies = jar;
        }
    }

    private static HttpClient CreateGooglevideoMediaClient()
    {
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            CookieContainer = _cookies,
            UseCookies = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(YouTubeHttpRuntimeConfig.ConnectTimeoutSeconds),
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }
        };
        TryApplyExplicitProxy(sockets);

        var pipeline = new DiagnosticHttpLoggingHandler(new ForceHttp11Handler(sockets));
        var c = new HttpClient(pipeline)
        {
            Timeout = TimeSpan.FromMinutes(YouTubeHttpRuntimeConfig.RequestTimeoutMinutes)
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(HttpUserAgent.Default);
        return c;
    }

    private static HttpClient CreateClient()
    {
        // SocketsHttpHandler + explicit TLS: avoids "SSL connection could not be established"
        // on some Windows setups where legacy defaults or Schannel negotiation fails for google/youtube.
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            CookieContainer = _cookies,
            UseCookies = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(YouTubeHttpRuntimeConfig.ConnectTimeoutSeconds),
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }
        };
        TryApplyExplicitProxy(sockets);

        // Prefer HTTP/1.1: fewer middlebox / HTTP/2 edge-case resets to googlevideo / youtube.
        // DiagnosticHttpLoggingHandler checks AppDiagnostics.LogHttpTraffic per request (lazy clients stay correct).
        var pipeline = new DiagnosticHttpLoggingHandler(new ForceHttp11Handler(sockets));

        var c = new HttpClient(pipeline)
        {
            Timeout = TimeSpan.FromMinutes(YouTubeHttpRuntimeConfig.RequestTimeoutMinutes)
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(HttpUserAgent.Default);
        return c;
    }

    /// <summary>
    /// yt-dlp-style <c>--proxy</c>: route YouTube through an HTTP(S) proxy (local VPN client port).
    /// SOCKS proxies are not handled here — use an HTTP upstream from your VPN app if available.
    /// </summary>
    private static void TryApplyExplicitProxy(SocketsHttpHandler sockets)
    {
        var raw = YouTubeHttpRuntimeConfig.HttpProxyUrl;
        if (string.IsNullOrWhiteSpace(raw) && YouTubeHttpRuntimeConfig.PreferEnvironmentProxy)
        {
            raw = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
                ?? Environment.GetEnvironmentVariable("https_proxy")
                ?? Environment.GetEnvironmentVariable("http_proxy");
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        ApplyHttpProxyUri(sockets, raw.Trim());
    }

    private static void ApplyHttpProxyUri(SocketsHttpHandler sockets, string raw)
    {
        try
        {
            var uri = new Uri(raw, UriKind.Absolute);
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var proxy = new WebProxy(uri);
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var ui = uri.UserInfo;
                var colon = ui.IndexOf(':');
                if (colon >= 0)
                {
                    var user = Uri.UnescapeDataString(ui[..colon]);
                    var pass = colon < ui.Length - 1 ? Uri.UnescapeDataString(ui[(colon + 1)..]) : "";
                    proxy.Credentials = new NetworkCredential(user, pass);
                }
                else
                {
                    proxy.Credentials = new NetworkCredential(Uri.UnescapeDataString(ui), "");
                }
            }

            sockets.UseProxy = true;
            sockets.Proxy = proxy;
        }
        catch (UriFormatException)
        {
            // ignore invalid proxy URL; connection attempts will use handler defaults
        }
    }
}
