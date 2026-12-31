using VideoDownloader.App.Models;

namespace VideoDownloader.App.Services;

public interface IStreamDownloadEngine
{
    Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken);
}
