using System.Text;
using System.IO;

namespace VideoDownloader.App.Services;

public sealed class FileArchiveStore : IArchiveStore
{
    private readonly string _archiveFilePath;

    public FileArchiveStore(string archiveFilePath)
    {
        _archiveFilePath = archiveFilePath;
        var folder = Path.GetDirectoryName(_archiveFilePath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }
    }

    public async Task<bool> IsDownloadedAsync(string videoId, CancellationToken cancellationToken)
    {
        if (!File.Exists(_archiveFilePath))
        {
            return false;
        }

        await using var stream = new FileStream(_archiveFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (!reader.EndOfStream)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                continue;
            }

            var separator = line.IndexOf('|');
            var storedId = separator > 0 ? line[..separator] : line;
            if (string.Equals(storedId, videoId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public async Task MarkAsDownloadedAsync(string videoId, string outputPath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(_archiveFilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
        await using var writer = new StreamWriter(stream, Encoding.UTF8);
        await writer.WriteLineAsync($"{videoId}|{outputPath}|{DateTimeOffset.UtcNow:O}".AsMemory(), cancellationToken);
    }
}
