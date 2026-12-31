using System;
using VideoDownloader.App.Services.Settings;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Tunable HTTP timeouts and retry counts for native YouTube (mirrors yt-dlp-style knobs).
/// Applied from <see cref="UserSettings"/> before <see cref="YouTubeSharedHttp"/> clients are created.
/// </summary>
public static class YouTubeHttpRuntimeConfig
{
    public static int ConnectTimeoutSeconds { get; private set; } = 120;

    /// <summary>Overall <see cref="System.Net.Http.HttpClient.Timeout"/> per request (full operation).</summary>
    public static int RequestTimeoutMinutes { get; private set; } = 30;

    /// <summary>Transport retries for Innertube / HTML / playlist HTTP (<see cref="YouTubeHttpResilience"/>).</summary>
    public static int HttpRetryCount { get; private set; } = 4;

    /// <summary>Per-byte-range attempts for <c>googlevideo</c> chunk downloads (range retries in download pipeline).</summary>
    public static int MediaFragmentRetryCount { get; private set; } = 6;

    /// <summary>Explicit HTTP(S) proxy URL for native YouTube <c>HttpClient</c> (yt-dlp-style <c>--proxy</c>).</summary>
    public static string? HttpProxyUrl { get; private set; }

    /// <summary>When true and explicit proxy is empty, use <c>HTTPS_PROXY</c> / <c>HTTP_PROXY</c> environment variables.</summary>
    public static bool PreferEnvironmentProxy { get; private set; } = true;

    /// <summary>Innertube client list is expanded with multiple <c>gl</c> values (yt-dlp-style geo bypass).</summary>
    public static bool GeoBypassEnabled { get; private set; }

    /// <summary>Comma-separated ISO 3166-1 alpha-2 region codes for geo expansion.</summary>
    public static string GeoBypassCountriesCsv { get; private set; } = YouTubeInnertubeGeoBypass.DefaultCountriesCsv;

    /// <summary>
    /// CDN stream probe timeout; scales slightly above connect timeout so slow TLS paths do not cancel early.
    /// </summary>
    public static TimeSpan StreamProbeAttemptTimeout =>
        TimeSpan.FromSeconds(Math.Clamp(Math.Max(ConnectTimeoutSeconds + 15, 95), 30, 600));

    public static void Apply(UserSettings settings)
    {
        ConnectTimeoutSeconds = Math.Clamp(settings.YouTubeConnectTimeoutSeconds, 10, 600);
        RequestTimeoutMinutes = Math.Clamp(settings.YouTubeRequestTimeoutMinutes, 1, 120);
        HttpRetryCount = Math.Clamp(settings.YouTubeHttpRetryCount, 1, 30);
        MediaFragmentRetryCount = Math.Clamp(settings.YouTubeMediaFragmentRetryCount, 1, 30);
        var p = settings.YouTubeHttpProxy?.Trim();
        HttpProxyUrl = string.IsNullOrEmpty(p) ? null : p;
        PreferEnvironmentProxy = settings.YouTubePreferEnvironmentProxy;
        GeoBypassEnabled = settings.YouTubeGeoBypassEnabled;
        var g = settings.YouTubeGeoBypassCountries?.Trim();
        GeoBypassCountriesCsv = string.IsNullOrEmpty(g) ? YouTubeInnertubeGeoBypass.DefaultCountriesCsv : g;
    }
}
