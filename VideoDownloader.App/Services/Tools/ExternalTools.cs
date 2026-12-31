using System.IO;
using VideoDownloader.App.Services.Settings;

namespace VideoDownloader.App.Services.Tools;

/// <summary>Locates yt-dlp, ffmpeg and node next to the app, in tools\, AppData, or PATH.</summary>
public static class ExternalTools
{
    public const string YtDlpFileName = "yt-dlp.exe";
    public const string FfmpegFileName = "ffmpeg.exe";
    public const string NodeFileName = "node.exe";

    public static string GetWritableToolsDirectory()
    {
        var besideApp = Path.Combine(AppContext.BaseDirectory, "tools");
        if (CanWriteDirectory(besideApp))
        {
            return besideApp;
        }

        var appDataTools = Path.Combine(UserSettingsStore.GetAppDataDirectory(), "tools");
        Directory.CreateDirectory(appDataTools);
        return appDataTools;
    }

    public static string? FindYtDlp() => FindTool(YtDlpFileName);

    public static string? FindFfmpeg() => FindTool(FfmpegFileName);

    public static string? FindNode() => FindTool(NodeFileName);

    public static string? FindTool(string fileName)
    {
        foreach (var candidate in EnumerateCandidates(fileName))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return TryResolveFromPath(fileName);
    }

    private static IEnumerable<string> EnumerateCandidates(string fileName)
    {
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, fileName);
        yield return Path.Combine(baseDir, "tools", fileName);
        yield return Path.Combine(UserSettingsStore.GetAppDataDirectory(), "tools", fileName);

        if (string.Equals(fileName, FfmpegFileName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, NodeFileName, StringComparison.OrdinalIgnoreCase))
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(local, "Microsoft", "WinGet", "Links", fileName);
        }

        if (string.Equals(fileName, NodeFileName, StringComparison.OrdinalIgnoreCase))
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
        }
    }

    private static string? TryResolveFromPath(string fileName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var part in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(part.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore invalid PATH entries.
            }
        }

        return null;
    }

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
