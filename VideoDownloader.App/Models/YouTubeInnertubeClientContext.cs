namespace VideoDownloader.App.Models;

/// <summary>
/// Minimal Innertube client identity used to correlate stream URLs with HTTP headers for media fetches.
/// </summary>
public sealed record YouTubeInnertubeClientContext(
    string ClientName,
    string ClientVersion,
    int? AndroidSdkVersion,
    string? OsVersion);
