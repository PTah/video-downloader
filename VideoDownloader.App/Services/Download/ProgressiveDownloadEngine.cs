using System.IO;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services;
using VideoDownloader.App.Services.Hls;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Download;

public sealed class ProgressiveDownloadEngine : IStreamDownloadEngine
{
    public Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken) =>
        DownloadCoreAsync(request, metadata, cancellationToken, refreshedStreamOnce: false);

    private static async Task<DownloadResult> DownloadCoreAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken,
        bool refreshedStreamOnce)
    {
        if (metadata.Variants.Count == 0)
        {
            throw new InvalidOperationException("No download URL resolved.");
        }

        var source = metadata.Variants[0].ManifestUri;
        var outPath = OutputPathResolver.GetFullPath(request, metadata);
        var outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        if (!request.ForceRedownload &&
            request.SkipDownloadWhenOutputFileExists &&
            File.Exists(outPath))
        {
            var fi = new FileInfo(outPath);
            return new DownloadResult(fi.FullName, fi.Length, fi.LastWriteTimeUtc, true);
        }

        try
        {
            var bytes = await HlsHttp.GetBytesAsync(
                    source,
                    request.Url,
                    metadata.Variants[0],
                    request.Progress,
                    completedUnits: 0,
                    totalUnits: 1,
                    stage: "Progressive download",
                    cancellationToken,
                    request.DiagnosticLog)
                .ConfigureAwait(false);
            await File.WriteAllBytesAsync(outPath, bytes, cancellationToken).ConfigureAwait(false);
            request.Progress?.Report(new DownloadProgress(0, null, 1, 1, "Write file"));

            var info = new FileInfo(outPath);
            return new DownloadResult(info.FullName, info.Length, info.LastWriteTimeUtc, false);
        }
        catch (Exception ex) when (
            !refreshedStreamOnce
            && YouTubeStreamRefresh.LooksLikeYouTubeWatchUrl(request.Url)
            && YouTubeStreamRefresh.ShouldAttemptStreamUrlRefresh(ex, cancellationToken))
        {
            request.DiagnosticLog?.Invoke(
                "[Net] Progressive download failed; refreshing Innertube stream URLs and retrying once…");
            var player = new YouTubePlayerClient();
            var page = Uri.TryCreate(request.Url, UriKind.Absolute, out var u) ? u : null;
            var fresh = await player
                .GetMetadataAsync(
                    metadata.VideoId,
                    cancellationToken,
                    request.DiagnosticLog,
                    page,
                    request.Quality)
                .ConfigureAwait(false);
            var narrowed = YouTubeMetadataNarrower.Narrow(request, fresh);
            return await DownloadCoreAsync(request, narrowed, cancellationToken, refreshedStreamOnce: true)
                .ConfigureAwait(false);
        }
    }
}
