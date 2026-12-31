using System;
using System.IO;
using System.Linq;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Download;

namespace VideoDownloader.App.Services;

public sealed class DownloadCoordinator : IVideoDownloadCoordinator
{
    private readonly IReadOnlyList<IVideoPlatformExtractor> _extractors;
    private readonly IArchiveStore _archiveStore;
    private readonly IStreamDownloadEngine _streamDownloadEngine;

    public DownloadCoordinator(
        IReadOnlyList<IVideoPlatformExtractor> extractors,
        IArchiveStore archiveStore,
        IStreamDownloadEngine streamDownloadEngine)
    {
        _extractors = extractors;
        _archiveStore = archiveStore;
        _streamDownloadEngine = streamDownloadEngine;
    }

    public async Task<DownloadResult> RunAsync(
        DownloadRequest request,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url))
        {
            throw new InvalidOperationException("Invalid URL.");
        }

        var extractor = _extractors.FirstOrDefault(x => x.CanHandle(url));
        if (extractor is null)
        {
            throw new NotSupportedException($"No native extractor for host: {url.Host}");
        }

        onLog?.Invoke($"Extractor: {extractor.GetType().Name}");
        onLog?.Invoke("Resolving video metadata...");
        var metadata = await extractor.ExtractAsync(url, cancellationToken, onLog, request.Quality);
        onLog?.Invoke($"Video ID: {metadata.VideoId}");
        onLog?.Invoke($"Resolved title: {metadata.Title}");

        var finalPath = OutputPathResolver.GetFullPath(request, metadata);
        onLog?.Invoke($"Target file: {finalPath}");

        if (!request.ForceRedownload)
        {
            if (request.SkipDownloadWhenOutputFileExists && File.Exists(finalPath))
            {
                var fi = new FileInfo(finalPath);
                if (!await _archiveStore.IsDownloadedAsync(metadata.VideoId, cancellationToken))
                {
                    await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, fi.FullName, cancellationToken);
                }

                return new DownloadResult(
                    fi.FullName,
                    fi.Length,
                    fi.LastWriteTimeUtc,
                    true);
            }

            if (!request.SkipDownloadWhenOutputFileExists &&
                await _archiveStore.IsDownloadedAsync(metadata.VideoId, cancellationToken) &&
                File.Exists(finalPath))
            {
                var fileInfo = new FileInfo(finalPath);
                return new DownloadResult(
                    fileInfo.FullName,
                    fileInfo.Length,
                    fileInfo.LastWriteTimeUtc,
                    true);
            }
        }

        onLog?.Invoke("Downloading media...");
        var result = await _streamDownloadEngine.DownloadAsync(request, metadata, cancellationToken);
        await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, result.OutputPath, cancellationToken);
        return result;
    }
}
