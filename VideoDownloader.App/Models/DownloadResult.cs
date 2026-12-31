namespace VideoDownloader.App.Models;

public sealed record DownloadResult(
    string OutputPath,
    long FileSizeBytes,
    DateTime SavedAtUtc,
    bool WasAlreadyDownloaded);
