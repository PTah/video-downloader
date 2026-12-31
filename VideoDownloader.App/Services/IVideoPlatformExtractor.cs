using System;
using VideoDownloader.App.Models;

namespace VideoDownloader.App.Services;

public interface IVideoPlatformExtractor
{
    bool CanHandle(Uri url);

    Task<VideoMetadata> ExtractAsync(
        Uri url,
        CancellationToken cancellationToken,
        Action<string>? httpDiagnosticLog = null,
        DownloadQuality downloadQuality = DownloadQuality.Best);
}
