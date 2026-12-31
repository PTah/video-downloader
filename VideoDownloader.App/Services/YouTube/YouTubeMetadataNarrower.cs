using System;
using System.Linq;
using VideoDownloader.App.Models;

namespace VideoDownloader.App.Services.YouTube;

public static class YouTubeMetadataNarrower
{
    public static VideoMetadata Narrow(DownloadRequest request, VideoMetadata metadata)
    {
        if (!LooksLikeYouTubeUrl(request.Url))
        {
            return metadata;
        }

        var hasYouTubeLikeRoles = metadata.Variants.Any(v =>
            string.Equals(v.Role, "progressive", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.Role, "dash_video", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.Role, "dash_audio", StringComparison.OrdinalIgnoreCase));

        if (!hasYouTubeLikeRoles)
        {
            return metadata;
        }

        int? targetHeight = request.Quality switch
        {
            DownloadQuality.Q1440 => 1440,
            DownloadQuality.Q1080 => 1080,
            DownloadQuality.Q720 => 720,
            _ => null
        };

        var progressive = metadata.Variants.FirstOrDefault(v =>
            string.Equals(v.Role, "progressive", StringComparison.OrdinalIgnoreCase));

        var dashVideo = metadata.Variants
            .Where(v => string.Equals(v.Role, "dash_video", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(v => v.Height ?? 0)
            .ToList();

        var dashAudio = metadata.Variants
            .FirstOrDefault(v => string.Equals(v.Role, "dash_audio", StringComparison.OrdinalIgnoreCase));

        if (dashVideo.Count == 0 && progressive is not null)
        {
            // Only progressive.
            return metadata with { Variants = new[] { progressive } };
        }

        if (dashVideo.Count == 0)
        {
            throw new NotSupportedException("YouTube: no DASH video URL available.");
        }

        if (dashAudio is null)
        {
            throw new NotSupportedException("YouTube: no DASH audio URL available.");
        }

        if (targetHeight is null)
        {
            // Best: if progressive exists and is close enough to the best DASH, keep it for simplicity, else DASH.
            var bestDashH = dashVideo[0].Height ?? 0;
            var bestProgH = progressive?.Height ?? 0;

            if (progressive is not null && bestProgH > 0 && bestDashH > 0 && bestProgH >= bestDashH - 32)
            {
                return metadata with { Variants = new[] { progressive } };
            }

            return metadata with
            {
                Variants = new[] { dashVideo[0], dashAudio }
            };
        }

        // 1440/1080/720: pick DASH if we can get closer than progressive.
        var desired = targetHeight.Value;
        var pick = dashVideo
            .OrderBy(v => Math.Abs((v.Height ?? 0) - desired))
            .ThenByDescending(v => v.Height ?? 0)
            .First();

        if (progressive is not null && progressive.Height is > 0)
        {
            var progH = progressive.Height.Value;
            var pickH = pick.Height ?? 0;

            if (Math.Abs(pickH - desired) >= Math.Abs(progH - desired))
            {
                return metadata with { Variants = new[] { progressive } };
            }
        }

        return metadata with
        {
            Variants = new[] { pick, dashAudio }
        };
    }

    private static bool LooksLikeYouTubeUrl(string url) =>
        url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
}
