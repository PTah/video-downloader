using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using VideoDownloader.App.Services.Tools;

namespace VideoDownloader.App.Services.Mux;

public static class FfmpegTool
{
    public static string? TryResolveFfmpegPath()
    {
        var bundled = ExternalTools.FindFfmpeg();
        if (!string.IsNullOrWhiteSpace(bundled))
        {
            return bundled;
        }

        var fileName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var parts = pathVar.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            try
            {
                var candidate = Path.Combine(part, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // ignore invalid PATH entries
            }
        }

        // Common Windows install location (optional; best-effort)
        if (OperatingSystem.IsWindows())
        {
            var winget = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(winget))
            {
                var match = Directory.GetFiles(winget, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }

    public static async Task RunFfmpegAsync(
        string ffmpegPath,
        string arguments,
        Action<string> onLine,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var p = new Process { StartInfo = psi };

        p.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                onLine(e.Data!);
            }
        };

        p.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                onLine(e.Data!);
            }
        };

        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        try
        {
            await p.WaitForExitAsync(cancellationToken);
        }
        catch
        {
            try
            {
                p.Kill(entireProcessTree: true);
            }
            catch
            {
                // ignore
            }

            throw;
        }

        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg failed with exit code {p.ExitCode}.");
        }
    }
}
