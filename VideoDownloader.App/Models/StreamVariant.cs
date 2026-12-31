namespace VideoDownloader.App.Models;

// Role examples:
// - hls: ManifestUri is an m3u8
// - progressive: direct progressive MP4 URL
// - dash_video / dash_audio: DASH component URLs; typically muxed externally (ffmpeg) into a final MP4
public sealed record StreamVariant(
    string Id,
    int? Height,
    Uri ManifestUri,
    string Role,
    int? BitrateKbps,
    YouTubeInnertubeClientContext? InnertubeClient = null,
    /// <summary>Optional <c>responseContext.visitorData</c> from Innertube player — sent as X-Goog-Visitor-Id to googlevideo.</summary>
    string? YouTubeVisitorData = null);
