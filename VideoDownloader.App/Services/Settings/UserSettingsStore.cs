using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoDownloader.App;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Settings;

public sealed class UserSettings
{
    public string Url { get; set; } = string.Empty;
    public string OutputFolder { get; set; } = UserSettingsStore.DefaultOutputFolder();
    public int QualityIndex { get; set; } = 0; // 0=720,1=1080,2=1440,3=best
    public bool ForceRedownload { get; set; } = false;
    public bool RussianLanguage { get; set; } = false;

    /// <summary>When true, existing target .mp4 causes skip without requiring archive entry.</summary>
    public bool SkipDownloadWhenOutputFileExists { get; set; } = true;

    /// <summary>Optional Netscape-format cookie jar path for YouTube.</summary>
    public string? YouTubeCookiesFilePath { get; set; }

    /// <summary>If true, use yt-dlp process for YouTube downloads.</summary>
    public bool UseYtDlpForYouTube { get; set; } = false;

    /// <summary>Optional temp working folder for downloads/conversion.</summary>
    public string? TemporaryWorkFolder { get; set; }

    /// <summary>Log each media HTTP GET (host and status) to the download journal.</summary>
    public bool NetworkDiagnosticLog { get; set; } = true;

    /// <summary>TCP+TLS connect timeout for native YouTube HttpClient (SocketsHttpHandler.ConnectTimeout), seconds.</summary>
    public int YouTubeConnectTimeoutSeconds { get; set; } = 120;

    /// <summary>Overall HttpClient request timeout for YouTube (minutes).</summary>
    public int YouTubeRequestTimeoutMinutes { get; set; } = 30;

    /// <summary>Transport retry count for Innertube / watch HTML / playlist HTTP.</summary>
    public int YouTubeHttpRetryCount { get; set; } = 4;

    /// <summary>Per-range retry attempts when downloading <c>googlevideo</c> media chunks.</summary>
    public int YouTubeMediaFragmentRetryCount { get; set; } = 6;

    /// <summary>Optional HTTP(S) proxy for native YouTube traffic (same idea as yt-dlp <c>--proxy</c>). Example: http://127.0.0.1:7890</summary>
    public string? YouTubeHttpProxy { get; set; }

    /// <summary>When explicit <see cref="YouTubeHttpProxy"/> is empty, also check <c>HTTPS_PROXY</c> / <c>HTTP_PROXY</c>.</summary>
    public bool YouTubePreferEnvironmentProxy { get; set; } = true;

    /// <summary>Expand Innertube clients with multiple <c>gl</c> region codes (geo-style bypass, like yt-dlp <c>--geo-bypass</c> concept).</summary>
    public bool YouTubeGeoBypassEnabled { get; set; } = true;

    /// <summary>Comma-separated ISO 3166-1 alpha-2 codes; empty uses built-in default list.</summary>
    public string? YouTubeGeoBypassCountries { get; set; }

    /// <summary>When true, merge cookies from the local Chrome/Edge Default profile (Windows, Chromium SQLite). Off by default.</summary>
    public bool BrowserProfileCookieImportEnabled { get; set; }

    /// <summary><see cref="BrowserProfileCookieSourceValues.Chrome"/> or <see cref="BrowserProfileCookieSourceValues.Edge"/>.</summary>
    public string BrowserProfileCookieSource { get; set; } = BrowserProfileCookieSourceValues.Chrome;
}

public static class UserSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const string AppFolderName = "Yurudo";
    private const string LegacyAppFolderName = "PapaTramp.VideoDownloader";

    /// <summary>Default download folder for a new install: Videos\Yurudo of the current user.</summary>
    public static string DefaultOutputFolder()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(videos))
        {
            videos = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Videos");
        }

        return Path.Combine(videos, "Yurudo");
    }

    /// <summary>Per-user app folder (contains <c>settings.json</c>, logs, archive). Not next to the .exe.</summary>
    public static string GetAppDataDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = Path.Combine(local, AppFolderName);
        TryMigrateLegacyAppData(local, root);
        Directory.CreateDirectory(root);
        return root;
    }

    private static void TryMigrateLegacyAppData(string localAppData, string root)
    {
        var legacy = Path.Combine(localAppData, LegacyAppFolderName);
        if (!Directory.Exists(legacy))
        {
            return;
        }

        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            return;
        }

        try
        {
            if (!Directory.Exists(root))
            {
                Directory.Move(legacy, root);
                return;
            }
        }
        catch
        {
            // Fall through to copy when the legacy folder is locked.
        }

        try
        {
            Directory.CreateDirectory(root);
            foreach (var dir in Directory.GetDirectories(legacy, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(root, Path.GetRelativePath(legacy, dir)));
            }

            foreach (var file in Directory.GetFiles(legacy, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(root, Path.GetRelativePath(legacy, file));
                var destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                if (!File.Exists(dest))
                {
                    File.Copy(file, dest);
                }
            }
        }
        catch
        {
            // Keep the new folder even if some legacy files could not be copied.
        }
    }

    public static string GetSettingsPath()
    {
        return Path.Combine(GetAppDataDirectory(), "settings.json");
    }

    public static UserSettings Load()
    {
        try
        {
            var path = GetSettingsPath();
            if (!File.Exists(path))
            {
                return new UserSettings();
            }

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions) ?? new UserSettings();

            // Migration: older settings.json omitted this field; System.Text.Json would deserialize bool as false.
            if (!json.Contains("SkipDownloadWhenOutputFileExists", StringComparison.Ordinal))
            {
                settings.SkipDownloadWhenOutputFileExists = true;
            }
            if (!json.Contains("UseYtDlpForYouTube", StringComparison.Ordinal))
            {
                // Builds with NativeYouTubeOnly never used yt-dlp for downloads; keep migrated installs on native path.
                settings.UseYtDlpForYouTube = !BuildFlags.NativeYouTubeOnly;
            }

            if (!json.Contains("NetworkDiagnosticLog", StringComparison.Ordinal))
            {
                settings.NetworkDiagnosticLog = true;
            }

            if (!json.Contains("YouTubeConnectTimeoutSeconds", StringComparison.Ordinal))
            {
                settings.YouTubeConnectTimeoutSeconds = 120;
                settings.YouTubeRequestTimeoutMinutes = 30;
                settings.YouTubeHttpRetryCount = 4;
                settings.YouTubeMediaFragmentRetryCount = 6;
            }

            if (!json.Contains("YouTubeGeoBypassEnabled", StringComparison.Ordinal))
            {
                settings.YouTubeGeoBypassEnabled = true;
                settings.YouTubePreferEnvironmentProxy = true;
            }

            if (!json.Contains("BrowserProfileCookieImportEnabled", StringComparison.Ordinal))
            {
                settings.BrowserProfileCookieImportEnabled = false;
                settings.BrowserProfileCookieSource = BrowserProfileCookieSourceValues.Chrome;
            }

            if (BuildFlags.NativeYouTubeOnly)
            {
                settings.UseYtDlpForYouTube = false;
            }

            return settings;
        }
        catch
        {
            return new UserSettings();
        }
    }

    public static void Save(UserSettings settings)
    {
        var path = GetSettingsPath();
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(path, json);
    }
}
