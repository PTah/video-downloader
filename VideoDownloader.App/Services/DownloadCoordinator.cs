using System;
using System.IO;
using System.Linq;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Download;
using VideoDownloader.App.Services.Settings;
using VideoDownloader.App.Services.Tools;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services;

public sealed class DownloadCoordinator : IVideoDownloadCoordinator
{
    private readonly IReadOnlyList<IVideoPlatformExtractor> _extractors;
    private readonly IArchiveStore _archiveStore;
    private readonly IStreamDownloadEngine _streamDownloadEngine;
    private readonly YouTubeYtDlpDownloadEngine _ytDlpEngine = new();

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

        if (IsYouTube(url))
        {
            return await RunYouTubeAsync(request, url, onLog, cancellationToken).ConfigureAwait(false);
        }

        return await RunNativeAsync(request, url, onLog, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DownloadResult> RunYouTubeAsync(
        DownloadRequest request,
        Uri url,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        var toolsReady = true;
        try
        {
            await ToolBootstrapper.EnsureAsync(onLog, cancellationToken, request.RussianLanguage).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            toolsReady = false;
            onLog?.Invoke(request.RussianLanguage
                ? $"Не удалось подготовить yt-dlp: {ex.Message}. Пробую встроенный движок."
                : $"Could not prepare yt-dlp: {ex.Message}. Trying the built-in engine.");
        }

        ApplyAnonymousYouTubeSession();

        VideoMetadata? metadata = null;
        try
        {
            metadata = await ExtractYouTubeMetadataAsync(url, request, onLog, cancellationToken, useAccount: false)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ExceptionNeedsAccount(ex))
        {
            request = AttachAccountCookiesIfNeeded(request, onLog);
            if (HasSavedYouTubeAccount(request))
            {
                onLog?.Invoke(request.RussianLanguage
                    ? "Ролик без аккаунта не открывается. Повторяю разбор со входом YouTube."
                    : "This video needs a signed-in account. Retrying metadata with the YouTube login.");
                try
                {
                    metadata = await ExtractYouTubeMetadataAsync(url, request, onLog, cancellationToken, useAccount: true)
                        .ConfigureAwait(false);
                }
                catch (Exception retryEx) when (retryEx is not OperationCanceledException)
                {
                    onLog?.Invoke(request.RussianLanguage
                        ? $"Нативный разбор YouTube не удался, качаю через yt-dlp: {retryEx.Message}"
                        : $"Native YouTube metadata failed; downloading with yt-dlp: {retryEx.Message}");
                }
            }
            else
            {
                onLog?.Invoke(request.RussianLanguage
                    ? "Ролик без аккаунта не открывается. Качаю через yt-dlp, затем возьму вход, если понадобится."
                    : "This video needs a signed-in account. Trying yt-dlp, then taking a login if needed.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onLog?.Invoke(request.RussianLanguage
                ? $"Нативный разбор YouTube не удался, качаю через yt-dlp: {ex.Message}"
                : $"Native YouTube metadata failed; downloading with yt-dlp: {ex.Message}");
        }

        if (metadata is not null)
        {
            var skip = await TrySkipExistingAsync(request, metadata, cancellationToken).ConfigureAwait(false);
            if (skip is not null)
            {
                return skip;
            }
        }

        onLog?.Invoke("Downloading media...");
        Exception? lastYtError = null;
        if (toolsReady)
        {
            try
            {
                return await DownloadYouTubeWithYtDlpAsync(request, url, metadata, onLog, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ytEx) when (ytEx is not OperationCanceledException && ExceptionNeedsAccount(ytEx))
            {
                lastYtError = ytEx;
                request = AttachAccountCookiesIfNeeded(request, onLog);
                if (HasSavedYouTubeAccount(request))
                {
                    try
                    {
                        return await DownloadYouTubeWithYtDlpAsync(request, url, metadata, onLog, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception retryEx) when (retryEx is not OperationCanceledException)
                    {
                        lastYtError = retryEx;
                    }
                }

                if (metadata is null && !HasSavedYouTubeAccount(request))
                {
                    throw AccountRequired(request, lastYtError);
                }

                if (metadata is not null)
                {
                    onLog?.Invoke(request.RussianLanguage
                        ? $"yt-dlp не смог скачать, пробую встроенный движок: {lastYtError.Message}"
                        : $"yt-dlp failed; trying the built-in engine: {lastYtError.Message}");
                }
                else if (lastYtError is not null && ExceptionNeedsAccount(lastYtError))
                {
                    throw AccountRequired(request, lastYtError);
                }
                else if (lastYtError is not null)
                {
                    throw lastYtError;
                }
            }
            catch (Exception ytEx) when (ytEx is not OperationCanceledException && metadata is not null)
            {
                lastYtError = ytEx;
                onLog?.Invoke(request.RussianLanguage
                    ? $"yt-dlp не смог скачать, пробую встроенный движок: {ytEx.Message}"
                    : $"yt-dlp failed; trying the built-in engine: {ytEx.Message}");
            }
        }

        if (metadata is null)
        {
            if (lastYtError is not null && ExceptionNeedsAccount(lastYtError))
            {
                throw AccountRequired(request, lastYtError);
            }

            if (lastYtError is not null)
            {
                throw lastYtError;
            }

            throw new InvalidOperationException(request.RussianLanguage
                ? "Не удалось скачать ролик: нет yt-dlp и не удалось разобрать страницу YouTube."
                : "Could not download the video: yt-dlp is unavailable and YouTube metadata could not be resolved.");
        }

        ApplyAnonymousYouTubeSession();
        try
        {
            var native = await _streamDownloadEngine.DownloadAsync(request, metadata, cancellationToken)
                .ConfigureAwait(false);
            await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, native.OutputPath, cancellationToken)
                .ConfigureAwait(false);
            return native;
        }
        catch (Exception nativeEx) when (nativeEx is not OperationCanceledException && ExceptionNeedsAccount(nativeEx))
        {
            request = AttachAccountCookiesIfNeeded(request, onLog);
            if (!HasSavedYouTubeAccount(request))
            {
                throw AccountRequired(request, nativeEx);
            }

            onLog?.Invoke(request.RussianLanguage
                ? "Встроенный движок без аккаунта не справился. Повторяю со входом YouTube."
                : "The built-in engine needs a signed-in account. Retrying with the YouTube login.");
            ApplySavedYouTubeAccount(request);
            try
            {
                var native = await _streamDownloadEngine.DownloadAsync(request, metadata, cancellationToken)
                    .ConfigureAwait(false);
                await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, native.OutputPath, cancellationToken)
                    .ConfigureAwait(false);
                return native;
            }
            catch (Exception retryEx) when (retryEx is not OperationCanceledException && ExceptionNeedsAccount(retryEx))
            {
                throw AccountRequired(request, retryEx);
            }
        }
    }

    private async Task<DownloadResult> DownloadYouTubeWithYtDlpAsync(
        DownloadRequest request,
        Uri url,
        VideoMetadata? metadata,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        var result = await _ytDlpEngine.DownloadAsync(request, onLog, cancellationToken).ConfigureAwait(false);
        var videoId = metadata?.VideoId ?? TryGetYouTubeId(url) ?? result.OutputPath;
        await _archiveStore.MarkAsDownloadedAsync(videoId, result.OutputPath, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<VideoMetadata> ExtractYouTubeMetadataAsync(
        Uri url,
        DownloadRequest request,
        Action<string>? onLog,
        CancellationToken cancellationToken,
        bool useAccount)
    {
        if (useAccount)
        {
            ApplySavedYouTubeAccount(request);
        }
        else
        {
            ApplyAnonymousYouTubeSession();
        }

        var extractor = _extractors.FirstOrDefault(x => x.CanHandle(url));
        if (extractor is null)
        {
            throw new NotSupportedException($"No native extractor for host: {url.Host}");
        }

        onLog?.Invoke("Resolving video metadata...");
        var metadata = await extractor.ExtractAsync(url, cancellationToken, onLog, request.Quality)
            .ConfigureAwait(false);
        onLog?.Invoke($"Video ID: {metadata.VideoId}");
        onLog?.Invoke($"Resolved title: {metadata.Title}");
        return metadata;
    }

    private static readonly object CookieAcquireSync = new();

    private static bool HasSavedYouTubeAccount(DownloadRequest request) =>
        NetscapeCookieFile.FileHasLoginCookies(request.YouTubeCookiesFilePath) ||
        YouTubeAccountAccess.HasCookiesFile(request.YouTubeCookiesFilePath) ||
        request.BrowserProfileCookieImportEnabled;

    private static bool ExceptionNeedsAccount(Exception ex) =>
        YouTubeAccountAccess.LooksLikeAccountRequired(ex.Message) ||
        (ex.InnerException is not null && YouTubeAccountAccess.LooksLikeAccountRequired(ex.InnerException.Message));

    private static DownloadRequest AttachAccountCookiesIfNeeded(DownloadRequest request, Action<string>? onLog)
    {
        if (NetscapeCookieFile.FileHasLoginCookies(request.YouTubeCookiesFilePath))
        {
            return request;
        }

        lock (CookieAcquireSync)
        {
            if (NetscapeCookieFile.FileHasLoginCookies(request.YouTubeCookiesFilePath))
            {
                return request;
            }

            if (NetscapeCookieFile.FileHasLoginCookies(YouTubeCookieAcquisition.DefaultCookiePath))
            {
                YouTubeCookieAcquisition.PersistCookiePath(YouTubeCookieAcquisition.DefaultCookiePath);
                return request with { YouTubeCookiesFilePath = YouTubeCookieAcquisition.DefaultCookiePath };
            }

            var exported = YouTubeCookieAcquisition.TryExportBrowserLoginCookies(onLog, request.RussianLanguage);
            if (!string.IsNullOrWhiteSpace(exported))
            {
                return request with { YouTubeCookiesFilePath = exported };
            }

            return request;
        }
    }

    private static YouTubeAccountRequiredException AccountRequired(DownloadRequest request, Exception? inner)
    {
        var message = request.RussianLanguage
            ? "Для этого ролика нужен вход в YouTube. Расширение Chrome не требуется: Юрудо возьмёт cookies из браузера или откроет окно входа."
            : "This video needs a YouTube login. The Chrome extension is not required: Yurudo will take cookies from the browser or open a sign-in window.";
        return inner is null
            ? new YouTubeAccountRequiredException(message)
            : new YouTubeAccountRequiredException(message, inner);
    }

    private static void ApplyAnonymousYouTubeSession() =>
        YouTubeSharedHttp.ApplyCookies(new UserSettings
        {
            YouTubeCookiesFilePath = null,
            BrowserProfileCookieImportEnabled = false
        });

    private static void ApplySavedYouTubeAccount(DownloadRequest request) =>
        YouTubeSharedHttp.ApplyCookies(new UserSettings
        {
            YouTubeCookiesFilePath = request.YouTubeCookiesFilePath,
            BrowserProfileCookieImportEnabled = request.BrowserProfileCookieImportEnabled,
            BrowserProfileCookieSource = string.IsNullOrWhiteSpace(request.BrowserProfileCookieSource)
                ? BrowserProfileCookieSourceValues.Chrome
                : request.BrowserProfileCookieSource
        });

    private async Task<DownloadResult> RunNativeAsync(
        DownloadRequest request,
        Uri url,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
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

        var skip = await TrySkipExistingAsync(request, metadata, cancellationToken).ConfigureAwait(false);
        if (skip is not null)
        {
            return skip;
        }

        onLog?.Invoke("Downloading media...");
        var result = await _streamDownloadEngine.DownloadAsync(request, metadata, cancellationToken);
        await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, result.OutputPath, cancellationToken);
        return result;
    }

    private async Task<DownloadResult?> TrySkipExistingAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken)
    {
        var finalPath = OutputPathResolver.GetFullPath(request, metadata);
        if (request.ForceRedownload)
        {
            return null;
        }

        if (request.SkipDownloadWhenOutputFileExists && File.Exists(finalPath))
        {
            var fi = new FileInfo(finalPath);
            if (!await _archiveStore.IsDownloadedAsync(metadata.VideoId, cancellationToken))
            {
                await _archiveStore.MarkAsDownloadedAsync(metadata.VideoId, fi.FullName, cancellationToken);
            }

            return new DownloadResult(fi.FullName, fi.Length, fi.LastWriteTimeUtc, true);
        }

        if (!request.SkipDownloadWhenOutputFileExists &&
            await _archiveStore.IsDownloadedAsync(metadata.VideoId, cancellationToken) &&
            File.Exists(finalPath))
        {
            var fileInfo = new FileInfo(finalPath);
            return new DownloadResult(fileInfo.FullName, fileInfo.Length, fileInfo.LastWriteTimeUtc, true);
        }

        return null;
    }

    private static bool IsYouTube(Uri url) =>
        url.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        url.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);

    private static string? TryGetYouTubeId(Uri url)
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
