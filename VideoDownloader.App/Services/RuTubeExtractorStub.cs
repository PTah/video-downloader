using System;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Rutube;

namespace VideoDownloader.App.Services;

public sealed class RuTubeExtractor : IVideoPlatformExtractor
{
    public bool CanHandle(Uri url) =>
        url.Host.Contains("rutube.ru", StringComparison.OrdinalIgnoreCase);

    public async Task<VideoMetadata> ExtractAsync(
        Uri url,
        CancellationToken cancellationToken,
        Action<string>? httpDiagnosticLog = null,
        DownloadQuality downloadQuality = DownloadQuality.Best)
    {
        _ = downloadQuality;
        var id = ExtractVideoId(url) ?? throw new InvalidOperationException("Could not parse RuTube video id from URL.");
        return await RutubeVideoInfoClient.GetMetadataAsync(id, url, cancellationToken);
    }

    private static string? ExtractVideoId(Uri url)
    {
        // expected format: /video/{id}/
        var parts = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[0].Equals("video", StringComparison.OrdinalIgnoreCase))
        {
            return parts[1];
        }

        return null;
    }
}
