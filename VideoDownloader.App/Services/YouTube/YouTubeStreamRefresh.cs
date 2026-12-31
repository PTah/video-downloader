using System.IO;
using System.Net.Http;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>Detect transport failures where re-fetching Innertube stream URLs may help (expired googlevideo signature).</summary>
internal static class YouTubeStreamRefresh
{
    public static bool ShouldAttemptStreamUrlRefresh(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is NotSupportedException)
            {
                return false;
            }
        }

        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is HttpRequestException)
            {
                return true;
            }

            if (e is IOException)
            {
                return true;
            }

            if (e is TaskCanceledException)
            {
                return true;
            }
        }

        return false;
    }

    public static bool LooksLikeYouTubeWatchUrl(string? url) =>
        !string.IsNullOrEmpty(url) &&
        (url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
         url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase));
}
