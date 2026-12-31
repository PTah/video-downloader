namespace VideoDownloader.App.Models;

public sealed record VideoMetadata(
    string VideoId,
    string Title,
    IReadOnlyList<StreamVariant> Variants);
