using VideoDownloader.App.Models;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Download;

public sealed class SmartDownloadEngine : IStreamDownloadEngine
{
    private readonly Hls.HlsFmp4DownloadEngine _hls = new();
    private readonly ProgressiveDownloadEngine _progressive = new();
    private readonly YouTubeDashDownloadEngine _youTubeDash = new();

    public Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (metadata.Variants.Count == 0)
        {
            throw new InvalidOperationException("No variants to download.");
        }

        var narrowed = YouTubeMetadataNarrower.Narrow(request, metadata);
        if (narrowed.Variants.Count == 0)
        {
            throw new InvalidOperationException("No variants to download (after YouTube narrowing).");
        }

        // After narrowing, the effective strategy is defined by the first (and only) "primary" paths:
        // - hls: m3u8
        // - progressive: direct
        // - YouTube DASH: two variants: dash_video + dash_audio
        var v0 = narrowed.Variants[0];
        if (string.Equals(v0.Role, "dash_video", StringComparison.OrdinalIgnoreCase))
        {
            return _youTubeDash.DownloadAsync(request, narrowed, cancellationToken);
        }

        if (string.Equals(v0.Role, "progressive", StringComparison.OrdinalIgnoreCase))
        {
            return _progressive.DownloadAsync(request, narrowed, cancellationToken);
        }

        var uri = narrowed.Variants[0].ManifestUri;
        var isHls = uri.AbsoluteUri.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(v0.Role, "hls", StringComparison.OrdinalIgnoreCase);
        return isHls
            ? _hls.DownloadAsync(request, narrowed, cancellationToken)
            : _progressive.DownloadAsync(request, narrowed, cancellationToken);
    }
}
