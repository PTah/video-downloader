using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using VideoDownloader.App.Services.Http;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Minimal Netscape / curl cookie-jar parser (tab-separated) for YouTube-related cookies.
/// </summary>
public static class NetscapeCookieFile
{
    public static CookieContainer LoadContainer(string? path)
    {
        var jar = new CookieContainer();
        AddFromNetscapeFile(jar, path);
        return jar;
    }

    /// <summary>Append cookies parsed from a Netscape jar into an existing <see cref="CookieContainer"/>.</summary>
    public static void AddFromNetscapeFile(CookieContainer jar, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (line.Length == 0 || (line.StartsWith('#') && !line.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length < 7)
            {
                continue;
            }

            var domain = parts[0].Trim();
            var pathVal = string.IsNullOrEmpty(parts[2].Trim()) ? "/" : parts[2].Trim();
            var secure = parts[3].Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase);
            if (!long.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiryUnix))
            {
                continue;
            }

            var name = parts[5].Trim();
            var value = parts[6].Trim();
            if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(name))
            {
                continue;
            }

            var httpOnly = false;
            if (domain.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase))
            {
                httpOnly = true;
                domain = domain["#HttpOnly_".Length..];
            }

            if (expiryUnix > 0 && expiryUnix < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                continue;
            }

            DateTime? expUtc = expiryUnix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(expiryUnix).UtcDateTime
                : null;
            TryAddResolvedCookie(jar, domain, pathVal, secure, httpOnly, name, value, expUtc);
        }
    }

    /// <summary>Add one cookie if domain is YouTube/Google-related (same rules as Netscape import).</summary>
    internal static void TryAddResolvedCookie(
        CookieContainer jar,
        string domainField,
        string pathVal,
        bool secure,
        bool httpOnly,
        string name,
        string value,
        DateTime? expiresUtc)
    {
        var domain = domainField.Trim();
        if (domain.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase))
        {
            httpOnly = true;
            domain = domain["#HttpOnly_".Length..];
        }

        if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(name))
        {
            return;
        }

        if (!IsRelevantYoutubeCookieDomain(domain))
        {
            return;
        }

        if (string.IsNullOrEmpty(pathVal))
        {
            pathVal = "/";
        }

        var cookie = new Cookie(name, value, pathVal, domain)
        {
            Secure = secure,
            HttpOnly = httpOnly
        };
        if (expiresUtc.HasValue)
        {
            cookie.Expires = expiresUtc.Value.ToLocalTime();
        }

        foreach (var attach in EnumerateAttachUris(domain))
        {
            try
            {
                jar.Add(attach, cookie);
            }
            catch
            {
                // ignore malformed / strict container rules for this attach URI
            }
        }
    }

    private static bool IsRelevantYoutubeCookieDomain(string domain) =>
        domain.Contains("youtube", StringComparison.OrdinalIgnoreCase) ||
        domain.Contains("googlevideo", StringComparison.OrdinalIgnoreCase) ||
        domain.Contains("google.", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(domain, "google.com", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(domain, ".google.com", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<Uri> EnumerateAttachUris(string domainField)
    {
        // Netscape "domain" field may be like ".youtube.com" or "youtube.com" or a concrete host.
        var d = domainField.Trim();
        if (d.Length > 0 && d[0] == '.')
        {
            d = d[1..];
        }

        if (d.Length == 0)
        {
            yield break;
        }

        // Primary: attach to the cookie's own registrable-ish host.
        yield return new Uri($"https://{d}/");

        // YouTube playback often hits *.googlevideo.com while cookies may be stored under youtube/google domains.
        if (d.Contains("youtube", StringComparison.OrdinalIgnoreCase))
        {
            yield return new Uri("https://www.youtube.com/");
            yield return new Uri("https://youtube.com/");
            yield return new Uri("https://www.google.com/");
            yield return new Uri("https://google.com/");
            yield return new Uri("https://www.googlevideo.com/");
            yield return new Uri("https://googlevideo.com/");
        }
        else if (d.Contains("googlevideo", StringComparison.OrdinalIgnoreCase))
        {
            yield return new Uri("https://www.googlevideo.com/");
            yield return new Uri("https://googlevideo.com/");
        }
        else if (d.Contains("google", StringComparison.OrdinalIgnoreCase))
        {
            yield return new Uri("https://www.google.com/");
            yield return new Uri("https://google.com/");
        }
    }

    /// <summary>Structured stats after scanning a Netscape cookie file (same rules as <see cref="LoadContainer"/>).</summary>
    public sealed record NetscapeCookieAnalysisReport(
        bool FileExists,
        string? PathUsed,
        long FileSizeBytes,
        int TotalLines,
        int CommentOrEmptySkipped,
        int MalformedTabCountLines,
        int ExpiredLines,
        int NonYoutubeDomainLines,
        int YoutubeAcceptedLines,
        IReadOnlyList<string> CookieNamesSample,
        IReadOnlyList<string> DomainsSample);

    /// <summary>Result of GET https://www.youtube.com/ using cookies loaded from file.</summary>
    public sealed record YoutubeCookieHttpProbeResult(bool ReachedServer, int? StatusCode, string? ErrorMessage);

    public static NetscapeCookieAnalysisReport AnalyzeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new NetscapeCookieAnalysisReport(
                FileExists: false,
                PathUsed: path,
                FileSizeBytes: 0,
                TotalLines: 0,
                CommentOrEmptySkipped: 0,
                MalformedTabCountLines: 0,
                ExpiredLines: 0,
                NonYoutubeDomainLines: 0,
                YoutubeAcceptedLines: 0,
                CookieNamesSample: Array.Empty<string>(),
                DomainsSample: Array.Empty<string>());
        }

        var fi = new FileInfo(path);
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var nameSet = new HashSet<string>(StringComparer.Ordinal);
        var domainSet = new HashSet<string>(StringComparer.Ordinal);

        var totalLines = 0;
        var commentEmpty = 0;
        var malformed = 0;
        var expired = 0;
        var nonYt = 0;
        var accepted = 0;

        foreach (var raw in File.ReadAllLines(path))
        {
            totalLines++;
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (line.Length == 0 || (line.StartsWith('#') && !line.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase)))
            {
                commentEmpty++;
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length < 7)
            {
                malformed++;
                continue;
            }

            var domain = parts[0].Trim();
            var name = parts[5].Trim();
            if (!long.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiryUnix))
            {
                malformed++;
                continue;
            }

            if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(name))
            {
                malformed++;
                continue;
            }

            if (domain.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase))
            {
                domain = domain["#HttpOnly_".Length..];
            }

            if (expiryUnix > 0 && expiryUnix < nowUnix)
            {
                expired++;
                continue;
            }

            if (!IsRelevantYoutubeCookieDomain(domain))
            {
                nonYt++;
                continue;
            }

            accepted++;
            nameSet.Add(name);
            domainSet.Add(domain);
        }

        static IReadOnlyList<string> TakeSortedSample(HashSet<string> set, int max)
        {
            if (set.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(set);
            list.Sort(StringComparer.Ordinal);
            if (list.Count > max)
            {
                list.RemoveRange(max, list.Count - max);
            }

            return list;
        }

        return new NetscapeCookieAnalysisReport(
            FileExists: true,
            PathUsed: path,
            FileSizeBytes: fi.Length,
            TotalLines: totalLines,
            CommentOrEmptySkipped: commentEmpty,
            MalformedTabCountLines: malformed,
            ExpiredLines: expired,
            NonYoutubeDomainLines: nonYt,
            YoutubeAcceptedLines: accepted,
            CookieNamesSample: TakeSortedSample(nameSet, 24),
            DomainsSample: TakeSortedSample(domainSet, 12));
    }

    /// <summary>
    /// GET https://www.youtube.com/ with the same cookie jar as downloads use (checks format load + network path).
    /// Does not prove account login; only that the file parses and the host responds.
    /// </summary>
    public static async Task<YoutubeCookieHttpProbeResult> ProbeYoutubeHomeAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new YoutubeCookieHttpProbeResult(false, null, "File not found.");
        }

        try
        {
            var jar = LoadContainer(path);
            HttpMessageHandler inner = new DiagnosticHttpLoggingHandler(new SocketsHttpHandler
            {
                CookieContainer = jar,
                UseCookies = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            });

            using var client = new HttpClient(inner) { Timeout = TimeSpan.FromSeconds(35) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(HttpUserAgent.Default);
            using var response = await client
                .GetAsync(new Uri("https://www.youtube.com/"), HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            return new YoutubeCookieHttpProbeResult(true, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            return new YoutubeCookieHttpProbeResult(false, null, ex.Message);
        }
    }

    public static bool FileHasLoginCookies(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.TrimEnd('\r').TrimStart('\uFEFF');
            if (line.Length == 0 || (line.StartsWith('#') && !line.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length < 7)
            {
                continue;
            }

            var name = parts[5].Trim();
            if (!long.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiryUnix))
            {
                continue;
            }

            if (expiryUnix > 0 && expiryUnix < nowUnix)
            {
                continue;
            }

            if (IsLoginCookieName(name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLoginCookieName(string name) =>
        name.Equals("SID", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("SAPISID", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("LOGIN_INFO", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("__Secure-1PSID", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("__Secure-3PSID", StringComparison.OrdinalIgnoreCase);

    public static void WriteFromContainer(string path, CookieContainer jar)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var uris = new[]
        {
            "https://www.youtube.com/",
            "https://youtube.com/",
            "https://m.youtube.com/",
            "https://accounts.google.com/",
            "https://www.google.com/",
            "https://google.com/"
        };

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lines = new List<string>
        {
            "# Netscape HTTP Cookie File",
            "# Generated by Yurudo"
        };

        foreach (var uriText in uris)
        {
            CookieCollection cookies;
            try
            {
                cookies = jar.GetCookies(new Uri(uriText));
            }
            catch
            {
                continue;
            }

            foreach (Cookie cookie in cookies)
            {
                var domain = string.IsNullOrWhiteSpace(cookie.Domain) ? new Uri(uriText).Host : cookie.Domain;
                var key = $"{domain}\n{cookie.Name}\n{cookie.Path}";
                if (!seen.Add(key))
                {
                    continue;
                }

                var include = domain.StartsWith(".", StringComparison.Ordinal) ? "TRUE" : "FALSE";
                var secure = cookie.Secure ? "TRUE" : "FALSE";
                var expiry = cookie.Expires > DateTime.MinValue && cookie.Expires < DateTime.MaxValue
                    ? new DateTimeOffset(cookie.Expires.ToUniversalTime()).ToUnixTimeSeconds()
                    : 0;
                var domainField = cookie.HttpOnly ? "#HttpOnly_" + domain : domain;
                var cookiePath = string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path;
                lines.Add(string.Join("\t",
                    domainField,
                    include,
                    cookiePath,
                    secure,
                    expiry.ToString(CultureInfo.InvariantCulture),
                    cookie.Name,
                    cookie.Value ?? string.Empty));
            }
        }

        File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false));
    }
}
