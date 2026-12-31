namespace VideoDownloader.App.Models;

public readonly struct DownloadProgress
{
    public DownloadProgress(
        long downloadedBytes,
        long? totalBytes,
        int completedUnits,
        int totalUnits,
        string stage)
    {
        DownloadedBytes = downloadedBytes;
        TotalBytes = totalBytes;
        CompletedUnits = completedUnits;
        TotalUnits = totalUnits;
        Stage = stage;
    }

    public long DownloadedBytes { get; }
    public long? TotalBytes { get; }
    public int CompletedUnits { get; }
    public int TotalUnits { get; }
    public string Stage { get; }

    public double Fraction
    {
        get
        {
            if (TotalBytes is > 0)
            {
                return Math.Clamp((double)DownloadedBytes / TotalBytes.Value, 0d, 1d);
            }

            if (TotalUnits > 0)
            {
                return Math.Clamp((double)CompletedUnits / TotalUnits, 0d, 1d);
            }

            return 0d;
        }
    }
}
