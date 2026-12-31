using System;
using System.Linq;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services;

public sealed class YouTubeExtractor : IVideoPlatformExtractor
{
    private readonly YouTubePlayerClient _player = new();

    public bool CanHandle(Uri url) =>
        url.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        url.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);

    public async Task<VideoMetadata> ExtractAsync(
        Uri url,
        CancellationToken cancellationToken,
        Action<string>? httpDiagnosticLog = null,
        DownloadQuality downloadQuality = DownloadQuality.Best)
    {
        var id = ExtractVideoId(url) ?? throw new InvalidOperationException("Could not parse YouTube video id from URL.");
        return await _player
            .GetMetadataAsync(id, cancellationToken, httpDiagnosticLog, url, downloadQuality)
            .ConfigureAwait(false);
    }

    private static string? ExtractVideoId(Uri url)
    {
        if (url.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            return url.AbsolutePath.Trim('/').Split('/').FirstOrDefault();
        }

        var query = url.Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && parts[0] == "v")
            {
                return Uri.UnescapeDataString(parts[1]);
            }
        }

        return null;
    }
}
