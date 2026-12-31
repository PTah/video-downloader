using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Tools;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Download;

public sealed class YouTubeYtDlpDownloadEngine
{
    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        Action<string>? onLog,
        CancellationToken cancellationToken)
    {
        var tools = await ToolBootstrapper.EnsureAsync(onLog, cancellationToken, request.RussianLanguage)
            .ConfigureAwait(false);

        onLog?.Invoke(request.RussianLanguage ? "YouTube: качаю через yt-dlp" : "YouTube mode: yt-dlp process");
        onLog?.Invoke($"yt-dlp: {tools.YtDlpPath}");
        onLog?.Invoke($"ffmpeg: {tools.FfmpegPath}");
        onLog?.Invoke($"node: {tools.NodePath}");
        onLog?.Invoke(request.RussianLanguage
            ? "YouTube: сначала без входа в аккаунт."
            : "YouTube: trying without a signed-in account first.");

        try
        {
            return await DownloadCoreAsync(request, tools, onLog, cancellationToken, useCookies: false)
                .ConfigureAwait(false);
        }
        catch (YouTubeYtDlpException ex) when (
            YouTubeAccountAccess.LooksLikeAccountRequired(ex.Output) &&
            YouTubeAccountAccess.HasCookiesFile(request.YouTubeCookiesFilePath))
        {
            onLog?.Invoke(request.RussianLanguage
                ? "Ролик без аккаунта не открывается. Повторяю скачивание с сохранённым входом YouTube."
                : "This video needs a signed-in account. Retrying with the saved YouTube login.");
            return await DownloadCoreAsync(request, tools, onLog, cancellationToken, useCookies: true)
                .ConfigureAwait(false);
        }
        catch (YouTubeYtDlpException ex) when (YouTubeAccountAccess.LooksLikeBotCheck(ex.Output))
        {
            throw new InvalidOperationException(request.RussianLanguage
                ? "YouTube просит подтвердить, что вы не бот. Вход в аккаунт для этого не используется, чтобы не рисковать баном. Подождите или смените сеть и повторите."
                : "YouTube asked to confirm you are not a bot. The app does not send account cookies for that check, to avoid account risk. Wait or change network and retry.", ex);
        }
    }

    private async Task<DownloadResult> DownloadCoreAsync(
        DownloadRequest request,
        ToolBootstrapper.ToolSet tools,
        Action<string>? onLog,
        CancellationToken cancellationToken,
        bool useCookies)
    {
        var outDir = request.OutputFolder;
        Directory.CreateDirectory(outDir);

        var template = BuildOutputTemplate(request.OutputFileName);
        var formatSelector = request.Quality switch
        {
            DownloadQuality.Q1440 => "bv*[height<=1440]+ba/b[height<=1440]/b",
            DownloadQuality.Q1080 => "bv*[height<=1080]+ba/b[height<=1080]/b",
            DownloadQuality.Q720 => "bv*[height<=720]+ba/b[height<=720]/b",
            _ => "bv*+ba/b"
        };

        var tempRoot = string.IsNullOrWhiteSpace(request.TemporaryWorkFolder)
            ? Path.GetTempPath()
            : request.TemporaryWorkFolder!;
        var tempDir = Path.Combine(tempRoot, "Yurudo", "ytdlp");
        Directory.CreateDirectory(tempDir);
        var before = DateTime.UtcNow;

        var args = new List<string>
        {
            "--js-runtimes", $"node:{tools.NodePath}",
            "--remote-components", "ejs:github",
            "--ffmpeg-location", tools.FfmpegPath,
            "--newline",
            "--progress",
            "--progress-template", "download:PROGRESS:%(progress._percent_str)s|%(progress._speed_str)s",
            "--no-playlist",
            "--merge-output-format", "mp4",
            "-f", formatSelector,
            "--paths", outDir,
            "--paths", $"temp:{tempDir}",
            "-o", template
        };

        if (useCookies && YouTubeAccountAccess.HasCookiesFile(request.YouTubeCookiesFilePath))
        {
            args.Add("--cookies");
            args.Add(request.YouTubeCookiesFilePath!);
        }

        var proxyUrl = YouTubeHttpRuntimeConfig.HttpProxyUrl;
        if (string.IsNullOrWhiteSpace(proxyUrl) && YouTubeHttpRuntimeConfig.PreferEnvironmentProxy)
        {
            proxyUrl = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                       ?? Environment.GetEnvironmentVariable("HTTP_PROXY");
        }

        if (!string.IsNullOrWhiteSpace(proxyUrl))
        {
            args.Add("--proxy");
            args.Add(proxyUrl);
        }

        if (request.ForceRedownload)
        {
            args.Add("--force-overwrites");
            args.Add("--no-continue");
        }
        else
        {
            args.Add("--continue");
            args.Add("--no-overwrites");
        }

        args.Add("--print");
        args.Add("after_move:filepath");
        args.Add(request.Url);

        var psi = new ProcessStartInfo
        {
            FileName = tools.YtDlpPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        string? finalPath = null;
        var candidatePaths = new List<string>();
        var wasAlreadyDownloaded = false;
        var outputLines = new List<string>();
        var outputLock = new object();

        void Capture(string line)
        {
            lock (outputLock)
            {
                outputLines.Add(line);
            }

            onLog?.Invoke(line);
        }

        p.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
            {
                return;
            }

            var line = e.Data!;
            Capture(line);
            if (line.Contains("already been downloaded", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
            {
                wasAlreadyDownloaded = true;
            }

            TryCollectCandidatePath(line, candidatePaths);
            MaybeUpdateProgress(line, request.Progress);
            if (line.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(line))
            {
                finalPath = line.Trim();
            }
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                Capture(e.Data!);
            }
        };

        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        try
        {
            await p.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        if (p.ExitCode != 0)
        {
            string output;
            lock (outputLock)
            {
                output = string.Join(Environment.NewLine, outputLines);
            }

            throw new YouTubeYtDlpException($"yt-dlp failed with exit code {p.ExitCode}.", output);
        }

        if (string.IsNullOrWhiteSpace(finalPath) || !File.Exists(finalPath))
        {
            finalPath = candidatePaths
                .Where(File.Exists)
                .OrderByDescending(path => new FileInfo(path).LastWriteTimeUtc)
                .FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(finalPath) || !File.Exists(finalPath))
        {
            finalPath = Directory.GetFiles(outDir, "*.mp4")
                .Select(x => new FileInfo(x))
                .Where(x => x.LastWriteTimeUtc >= before.AddMinutes(-5))
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .Select(x => x.FullName)
                .FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(finalPath) || !File.Exists(finalPath))
        {
            throw new InvalidOperationException("yt-dlp completed but resulting .mp4 was not found.");
        }

        var fi = new FileInfo(finalPath);
        request.Progress?.Report(new DownloadProgress(fi.Length, fi.Length, 1, 1, "yt-dlp done"));
        return new DownloadResult(fi.FullName, fi.Length, fi.LastWriteTimeUtc, wasAlreadyDownloaded);
    }

    private sealed class YouTubeYtDlpException : InvalidOperationException
    {
        public YouTubeYtDlpException(string message, string output)
            : base(string.IsNullOrWhiteSpace(output) ? message : message + Environment.NewLine + output)
        {
            Output = output ?? string.Empty;
        }

        public string Output { get; }
    }

    private static string BuildOutputTemplate(string? outputFileName)
    {
        if (string.IsNullOrWhiteSpace(outputFileName))
        {
            return "%(title)s.%(ext)s";
        }

        var name = outputFileName.Trim();
        if (name.Contains("%(ext)s", StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        if (name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        return name + ".%(ext)s";
    }

    private static void MaybeUpdateProgress(string line, IProgress<DownloadProgress>? progress)
    {
        if (progress is null)
        {
            return;
        }

        var normalized = line.StartsWith("PROGRESS:", StringComparison.OrdinalIgnoreCase)
            ? line["PROGRESS:".Length..].Trim()
            : line;

        var m = Regex.Match(normalized, @"(?<pct>\d{1,3}(\.\d+)?)%");
        if (!m.Success)
        {
            return;
        }

        if (!double.TryParse(m.Groups["pct"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
        {
            return;
        }

        p = Math.Clamp(p / 100d, 0d, 1d);
        progress.Report(new DownloadProgress((long)(p * 1000), 1000, 0, 1, "yt-dlp"));
    }

    private static void TryCollectCandidatePath(string line, List<string> paths)
    {
        var m = Regex.Match(line, @"([A-Za-z]:\\.*?\.(mp4|mkv|webm|m4a))", RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return;
        }

        var p = m.Groups[1].Value.Trim();
        if (!string.IsNullOrWhiteSpace(p) && !paths.Contains(p, StringComparer.OrdinalIgnoreCase))
        {
            paths.Add(p);
        }
    }
}
