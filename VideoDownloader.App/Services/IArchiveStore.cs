namespace VideoDownloader.App.Services;

public interface IArchiveStore
{
    Task<bool> IsDownloadedAsync(string videoId, CancellationToken cancellationToken);
    Task MarkAsDownloadedAsync(string videoId, string outputPath, CancellationToken cancellationToken);
}
