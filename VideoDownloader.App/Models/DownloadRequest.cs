namespace VideoDownloader.App.Models;

public sealed record DownloadRequest(
    string Url,
    string OutputFolder,
    string? OutputFileName,
    DownloadQuality Quality,
    bool ForceRedownload,
    bool RussianLanguage)
{
    /// <summary>
    /// If true: skip when the resolved output file already exists, even when the video ID is not recorded in the archive yet (common downloader behavior).
    /// If false: skip only when the ID is in the archive and the resolved file still exists.
    /// </summary>
    public bool SkipDownloadWhenOutputFileExists { get; init; } = true;

    /// <summary>
    /// Legacy settings field (kept for compatibility). Native builds ignore this flag.
    /// </summary>
    public bool UseYtDlpForYouTube { get; init; } = false;

    /// <summary>
    /// Optional Netscape cookies path for YouTube requests.
    /// Used only when a video cannot be opened without a signed-in account.
    /// </summary>
    public string? YouTubeCookiesFilePath { get; init; }

    /// <summary>When true, native YouTube retry may merge cookies from the local Chrome/Edge profile.</summary>
    public bool BrowserProfileCookieImportEnabled { get; init; }

    /// <summary>Chrome or Edge profile source for the optional cookie retry.</summary>
    public string? BrowserProfileCookieSource { get; init; }

    /// <summary>
    /// Optional temporary work folder for intermediate files.
    /// If null/empty, system temp directory is used.
    /// </summary>
    public string? TemporaryWorkFolder { get; init; }

    // Optional UI/progress channel (keeps download engines decoupled from WPF while avoiding wide interface churn).
    public IProgress<DownloadProgress>? Progress { get; init; }

    /// <summary>Optional log lines for HTTP diagnostics (host + status per media GET).</summary>
    public Action<string>? DiagnosticLog { get; init; }
}
