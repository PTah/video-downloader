using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services;
using VideoDownloader.App.Services.Hls;
using VideoDownloader.App.Services.Mux;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Download;

public sealed class YouTubeDashDownloadEngine : IStreamDownloadEngine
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
        if (metadata.Variants.Count < 2)
        {
            throw new InvalidOperationException("YouTube DASH requires video+audio variants.");
        }

        var video = metadata.Variants.Single(v => string.Equals(v.Role, "dash_video", StringComparison.OrdinalIgnoreCase));
        var audio = metadata.Variants.Single(v => string.Equals(v.Role, "dash_audio", StringComparison.OrdinalIgnoreCase));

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

        var tempRoot = string.IsNullOrWhiteSpace(request.TemporaryWorkFolder)
            ? Path.GetTempPath()
            : request.TemporaryWorkFolder!;
        var tmpDir = Path.Combine(tempRoot, "Yurudo", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        var videoTmp = Path.Combine(tmpDir, "video.mp4");
        var audioTmp = Path.Combine(tmpDir, "audio.m4a");

        try
        {
            request.Progress?.Report(new DownloadProgress(0, null, 0, 3, "YouTube DASH: video"));

            var vBytes = await HlsHttp.GetBytesAsync(
                    video.ManifestUri,
                    request.Url,
                    video,
                    request.Progress,
                    completedUnits: 0,
                    totalUnits: 1,
                    stage: "YouTube DASH: video",
                    cancellationToken,
                    request.DiagnosticLog)
                .ConfigureAwait(false);
            await File.WriteAllBytesAsync(videoTmp, vBytes, cancellationToken).ConfigureAwait(false);

            request.Progress?.Report(new DownloadProgress(0, null, 1, 3, "YouTube DASH: audio"));

            var aBytes = await HlsHttp.GetBytesAsync(
                    audio.ManifestUri,
                    request.Url,
                    audio,
                    request.Progress,
                    completedUnits: 0,
                    totalUnits: 1,
                    stage: "YouTube DASH: audio",
                    cancellationToken,
                    request.DiagnosticLog)
                .ConfigureAwait(false);
            await File.WriteAllBytesAsync(audioTmp, aBytes, cancellationToken).ConfigureAwait(false);

            request.Progress?.Report(new DownloadProgress(0, null, 2, 3, "YouTube DASH: mux (ffmpeg)"));

            var ffmpeg = FfmpegTool.TryResolveFfmpegPath();
            if (ffmpeg is null)
            {
                throw new NotSupportedException(
                    "YouTube DASH download requires `ffmpeg` available on PATH to mux video+audio into a single .mp4.");
            }

            // Copy video; force AAC so Windows players do not mute (Opus/odd audio-in-MP4).
            var args =
                $"-y -hide_banner -loglevel error -i \"{videoTmp}\" -i \"{audioTmp}\" " +
                $"-c:v copy -c:a aac -b:a 192k -movflags +faststart \"{outPath}\"";

            await FfmpegTool.RunFfmpegAsync(ffmpeg, args, _ => { }, cancellationToken).ConfigureAwait(false);
            request.Progress?.Report(new DownloadProgress(0, null, 3, 3, "YouTube DASH: done"));
        }
        catch (Exception ex) when (
            !refreshedStreamOnce
            && YouTubeStreamRefresh.LooksLikeYouTubeWatchUrl(request.Url)
            && YouTubeStreamRefresh.ShouldAttemptStreamUrlRefresh(ex, cancellationToken))
        {
            try
            {
                if (Directory.Exists(tmpDir))
                {
                    Directory.Delete(tmpDir, recursive: true);
                }
            }
            catch
            {
                // best-effort before retry
            }

            request.DiagnosticLog?.Invoke(
                "[Net] YouTube DASH download failed; refreshing Innertube stream URLs and retrying once…");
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
        finally
        {
            try
            {
                if (Directory.Exists(tmpDir))
                {
                    Directory.Delete(tmpDir, recursive: true);
                }
            }
            catch
            {
                // best-effort cleanup
            }
        }

        var info = new FileInfo(outPath);
        return new DownloadResult(info.FullName, info.Length, info.LastWriteTimeUtc, false);
    }
}
