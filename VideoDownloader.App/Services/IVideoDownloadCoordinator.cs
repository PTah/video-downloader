using VideoDownloader.App.Models;

namespace VideoDownloader.App.Services;

/// <summary>
/// Single entry for resolve metadata + download media (native extractors + stream engines).
/// yt-dlp fallback would be an alternate implementation when product/build allows it.
/// </summary>
public interface IVideoDownloadCoordinator
{
    Task<DownloadResult> RunAsync(
        DownloadRequest request,
        Action<string>? onLog,
        CancellationToken cancellationToken);
}
