using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using VideoDownloader.App.Services.Settings;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Tools;

/// <summary>
/// Downloads and updates yt-dlp, ffmpeg and node so a non-technical user does not install them by hand.
/// </summary>
public static class ToolBootstrapper
{
    private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private const string FfmpegZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";
    private const string NodeVersion = "22.24.0";
    private const int MinNodeMajor = 22;
    private static readonly string NodeZipUrl = $"https://nodejs.org/dist/v{NodeVersion}/node-v{NodeVersion}-win-x64.zip";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(12);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public sealed record ToolSet(string YtDlpPath, string FfmpegPath, string NodePath);

    public static async Task<ToolSet> EnsureAsync(
        Action<string>? log,
        CancellationToken cancellationToken,
        bool russianUi = true)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var toolsDir = ExternalTools.GetWritableToolsDirectory();
            Directory.CreateDirectory(toolsDir);

            var ytDlp = await EnsureStandaloneYtDlpAsync(toolsDir, log, russianUi, cancellationToken)
                .ConfigureAwait(false);

            if (ShouldCheckForUpdates())
            {
                log?.Invoke(russianUi
                    ? "Проверяю обновление yt-dlp…"
                    : "Checking for a yt-dlp update…");
                await TryUpdateYtDlpAsync(ytDlp, log, cancellationToken, russianUi).ConfigureAwait(false);
                MarkUpdateCheck();
            }

            var ffmpeg = await EnsureWritableNamedToolAsync(
                ExternalTools.FfmpegFileName,
                ExternalTools.FindFfmpeg,
                FfmpegZipUrl,
                toolsDir,
                log,
                russianUi
                    ? "Скачиваю ffmpeg — программу для склейки видео и звука…"
                    : "Downloading ffmpeg…",
                cancellationToken).ConfigureAwait(false);

            var node = await EnsureNodeAsync(toolsDir, log, russianUi, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(ytDlp) || !File.Exists(ffmpeg) || !File.Exists(node))
            {
                throw new InvalidOperationException(russianUi
                    ? "Не удалось подготовить yt-dlp, ffmpeg или Node.js. Проверьте интернет и повторите."
                    : "Could not prepare yt-dlp, ffmpeg, or Node.js. Check the internet connection and retry.");
            }

            log?.Invoke(russianUi
                ? "Инструменты готовы: yt-dlp, ffmpeg, node."
                : "Tools ready: yt-dlp, ffmpeg, node.");
            return new ToolSet(ytDlp, ffmpeg, node);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<string> EnsureStandaloneYtDlpAsync(
        string toolsDir,
        Action<string>? log,
        bool russianUi,
        CancellationToken cancellationToken)
    {
        var writable = Path.Combine(toolsDir, ExternalTools.YtDlpFileName);
        if (IsStandaloneYtDlp(writable))
        {
            return writable;
        }

        var existing = ExternalTools.FindYtDlp();
        if (IsStandaloneYtDlp(existing))
        {
            File.Copy(existing!, writable, overwrite: true);
            return writable;
        }

        log?.Invoke(russianUi
            ? "Скачиваю yt-dlp — программу для загрузки роликов…"
            : "Downloading yt-dlp…");
        await DownloadFileAsync(YtDlpUrl, writable, cancellationToken).ConfigureAwait(false);
        if (!IsStandaloneYtDlp(writable))
        {
            throw new InvalidOperationException(russianUi
                ? "Скачанный yt-dlp повреждён. Проверьте интернет и повторите."
                : "Downloaded yt-dlp is invalid. Check the internet connection and retry.");
        }

        return writable;
    }

    private static bool IsStandaloneYtDlp(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) &&
                   File.Exists(path) &&
                   new FileInfo(path).Length >= 2_000_000;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> EnsureWritableNamedToolAsync(
        string fileName,
        Func<string?> finder,
        string zipUrl,
        string toolsDir,
        Action<string>? log,
        string downloadMessage,
        CancellationToken cancellationToken)
    {
        var writable = Path.Combine(toolsDir, fileName);
        if (File.Exists(writable))
        {
            return writable;
        }

        var existing = finder();
        if (!string.IsNullOrWhiteSpace(existing) && File.Exists(existing))
        {
            File.Copy(existing, writable, overwrite: true);
            return writable;
        }

        log?.Invoke(downloadMessage);
        await DownloadAndExtractNamedFileAsync(zipUrl, fileName, writable, cancellationToken).ConfigureAwait(false);
        return writable;
    }

    private static async Task<string> EnsureNodeAsync(
        string toolsDir,
        Action<string>? log,
        bool russianUi,
        CancellationToken cancellationToken)
    {
        var writable = Path.Combine(toolsDir, ExternalTools.NodeFileName);
        if (File.Exists(writable) && IsSupportedNode(writable))
        {
            return writable;
        }

        var existing = ExternalTools.FindNode();
        if (!string.IsNullOrWhiteSpace(existing) && File.Exists(existing) && IsSupportedNode(existing))
        {
            if (!string.Equals(existing, writable, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(existing, writable, overwrite: true);
            }

            return File.Exists(writable) ? writable : existing;
        }

        log?.Invoke(russianUi
            ? "Скачиваю Node.js — он нужен yt-dlp для YouTube…"
            : "Downloading Node.js for yt-dlp…");
        await DownloadAndExtractNamedFileAsync(NodeZipUrl, ExternalTools.NodeFileName, writable, cancellationToken)
            .ConfigureAwait(false);
        return writable;
    }

    private static bool IsSupportedNode(string nodePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = nodePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--version");
            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            var output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(5000);
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return false;
            }

            var versionText = output.TrimStart('v', 'V');
            return Version.TryParse(versionText, out var version) && version.Major >= MinNodeMajor;
        }
        catch
        {
            return false;
        }
    }

    private static bool ShouldCheckForUpdates()
    {
        try
        {
            var stampPath = GetUpdateStampPath();
            if (!File.Exists(stampPath))
            {
                return true;
            }

            var text = File.ReadAllText(stampPath).Trim();
            return !DateTime.TryParse(text, null, System.Globalization.DateTimeStyles.RoundtripKind, out var last) ||
                   DateTime.UtcNow - last.ToUniversalTime() >= UpdateInterval;
        }
        catch
        {
            return true;
        }
    }

    private static void MarkUpdateCheck()
    {
        try
        {
            File.WriteAllText(GetUpdateStampPath(), DateTime.UtcNow.ToString("o"));
        }
        catch
        {
            // Non-fatal.
        }
    }

    private static string GetUpdateStampPath() =>
        Path.Combine(UserSettingsStore.GetAppDataDirectory(), "tools-update-utc.txt");

    private static async Task TryUpdateYtDlpAsync(
        string ytDlpPath,
        Action<string>? log,
        CancellationToken cancellationToken,
        bool russianUi)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytDlpPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-U");

            using var process = new Process { StartInfo = psi };
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var output = ((await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false))).Trim();
            if (!string.IsNullOrWhiteSpace(output))
            {
                foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    log?.Invoke(line);
                }
            }

            if (process.ExitCode != 0)
            {
                log?.Invoke(russianUi
                    ? "Обновить yt-dlp не удалось, оставляю текущую версию."
                    : "yt-dlp update failed; keeping the current version.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.Invoke(russianUi
                ? $"Обновить yt-dlp не удалось: {ex.Message}"
                : $"yt-dlp update failed: {ex.Message}");
        }
    }

    private static async Task DownloadFileAsync(string url, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".download";
        using var client = CreateHttpClient();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var output = File.Create(temp))
        {
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        }

        File.Copy(temp, destination, overwrite: true);
        File.Delete(temp);
    }

    private static async Task DownloadAndExtractNamedFileAsync(
        string zipUrl,
        string fileName,
        string destination,
        CancellationToken cancellationToken)
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"yurudo-{Guid.NewGuid():N}.zip");
        var tempDir = Path.Combine(Path.GetTempPath(), $"yurudo-{Guid.NewGuid():N}");
        try
        {
            await DownloadFileAsync(zipUrl, tempZip, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(tempDir);
            ZipFile.ExtractToDirectory(tempZip, tempDir);
            var found = Directory.GetFiles(tempDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
            if (found is null)
            {
                throw new InvalidOperationException($"В архиве нет файла {fileName}.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(found, destination, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true
        };
        var proxyUrl = YouTubeHttpRuntimeConfig.HttpProxyUrl;
        if (string.IsNullOrWhiteSpace(proxyUrl) && YouTubeHttpRuntimeConfig.PreferEnvironmentProxy)
        {
            proxyUrl = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                       ?? Environment.GetEnvironmentVariable("HTTP_PROXY");
        }

        if (!string.IsNullOrWhiteSpace(proxyUrl) && Uri.TryCreate(proxyUrl, UriKind.Absolute, out var proxyUri))
        {
            handler.Proxy = new System.Net.WebProxy(proxyUri);
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(20)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Yurudo-tool-bootstrap");
        return client;
    }
}
