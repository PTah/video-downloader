using System.IO;
using System.Linq;
using VideoDownloader.App.Models;

namespace VideoDownloader.App.Services;

public static class OutputPathResolver
{
    public static string GetOutputFileName(DownloadRequest request, VideoMetadata metadata)
    {
        if (!string.IsNullOrWhiteSpace(request.OutputFileName))
        {
            return request.OutputFileName;
        }

        return $"{SanitizeFileName(metadata.Title)}.mp4";
    }

    public static string GetFullPath(DownloadRequest request, VideoMetadata metadata)
    {
        var folder = request.OutputFolder.Trim();
        var fileName = GetOutputFileName(request, metadata);
        return Path.GetFullPath(Path.Combine(folder, fileName));
    }

    public static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        var sanitized = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "video" : sanitized;
    }
}