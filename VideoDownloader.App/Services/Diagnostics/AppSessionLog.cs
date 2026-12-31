using System.IO;
using System.Text;

namespace VideoDownloader.App.Services.Diagnostics;

/// <summary>
/// Thread-safe append to <c>dl_app.log</c> next to the executable (shared with <see cref="MainWindow"/> journal file sink).
/// </summary>
public static class AppSessionLog
{
    private static readonly object FileLock = new();

    public static string GetLogFilePath() =>
        Path.Combine(AppContext.BaseDirectory, "dl_app.log");

    /// <summary>Same format as legacy MainWindow file lines: <c>HH:mm:ss message</c>.</summary>
    public static void AppendRawLine(string line)
    {
        try
        {
            lock (FileLock)
            {
                File.AppendAllText(GetLogFilePath(), line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never break the UI if logging fails.
        }
    }

    /// <summary>Structured audit line with millisecond timestamp.</summary>
    public static void Write(string category, string message)
    {
        AppendRawLine($"{DateTime.Now:HH:mm:ss.fff} [{category}] {message}{Environment.NewLine}");
    }
}
