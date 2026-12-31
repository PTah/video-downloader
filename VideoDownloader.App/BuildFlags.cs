namespace VideoDownloader.App;

/// <summary>
/// Compile-time switches for experimental/native-first builds.
/// </summary>
public static class BuildFlags
{
    /// <summary>
    /// When true: never route YouTube downloads through external yt-dlp/node wrappers (even if settings ask for it).
    /// </summary>
    public const bool NativeYouTubeOnly = false;
}
