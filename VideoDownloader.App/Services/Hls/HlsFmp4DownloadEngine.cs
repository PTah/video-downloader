using System.Text.RegularExpressions;
using System.IO;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services;

namespace VideoDownloader.App.Services.Hls;

public sealed class HlsFmp4DownloadEngine : IStreamDownloadEngine
{
    // Very small, pragmatic HLS implementation focused on fMP4 playlists used by many CDNs.
    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request,
        VideoMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (metadata.Variants.Count == 0)
        {
            throw new InvalidOperationException("No HLS variant URLs were resolved.");
        }

        // For now, first variant is the manifest we discovered from API.
        var masterUri = metadata.Variants[0].ManifestUri;
        var pageReferer = request.Url;

        var masterText = await HlsHttp.GetStringAsync(masterUri, pageReferer, cancellationToken, request.DiagnosticLog);
        if (IsMasterPlaylist(masterText))
        {
            masterUri = await PickVariantAsync(masterUri, masterText, request.Quality, pageReferer, cancellationToken);
        }

        var mediaText = await HlsHttp.GetStringAsync(masterUri, pageReferer, cancellationToken, request.DiagnosticLog);

        // Collect init + segments
        var baseUri = masterUri;
        var lines = mediaText
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
            .Select(l => l.Trim())
            .ToList();

        var segmentUris = new List<Uri>();
        string? initUri = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryGetAttr(line, "URI", out var initRel))
                {
                    continue;
                }

                initUri = initRel;
            }
            else if (line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
            {
                segmentUris.Add(ResolveUri(baseUri, line));
            }
        }

        if (initUri is not null)
        {
            var init = ResolveUri(baseUri, initUri);
            segmentUris.Insert(0, init);
        }

        if (segmentUris.Count == 0)
        {
            throw new InvalidOperationException("No HLS media segments were found in playlist.");
        }

        var outPath = OutputPathResolver.GetFullPath(request, metadata);
        var outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        if (!request.ForceRedownload &&
            request.SkipDownloadWhenOutputFileExists &&
            File.Exists(outPath))
        {
            var fi = new FileInfo(outPath);
            return new DownloadResult(fi.FullName, fi.Length, fi.LastWriteTimeUtc, true);
        }

        await using var output = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        var totalSegs = segmentUris.Count;
        for (var i = 0; i < segmentUris.Count; i++)
        {
            var seg = segmentUris[i];
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await HlsHttp.GetBytesAsync(
                seg,
                pageReferer,
                streamVariant: null,
                request.Progress,
                completedUnits: i,
                totalUnits: totalSegs,
                stage: "HLS download",
                cancellationToken,
                request.DiagnosticLog);
            await output.WriteAsync(bytes, cancellationToken);
            request.Progress?.Report(new DownloadProgress(0, null, i + 1, totalSegs, "HLS write"));
        }

        var info = new FileInfo(outPath);
        return new DownloadResult(info.FullName, info.Length, info.LastWriteTimeUtc, false);
    }

    private static bool IsMasterPlaylist(string text) =>
        text.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase);

    private static Task<Uri> PickVariantAsync(
        Uri masterUri,
        string masterText,
        DownloadQuality quality,
        string? pageReferer,
        CancellationToken cancellationToken)
    {
        // Parse: #EXT-X-STREAM-INF:... BANDWIDTH=... RESOLUTION=1920x1080
        // Next non-comment line is the variant m3u8.
        var lines = masterText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        var options = new List<(int? Height, Uri Uri)>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int? height = null;
            var m = Regex.Match(line, @"RESOLUTION=(\d+)x(\d+)", RegexOptions.IgnoreCase);
            if (m.Success && int.TryParse(m.Groups[2].Value, out var h))
            {
                height = h;
            }

            // find next uri line
            var j = i + 1;
            while (j < lines.Length)
            {
                var next = lines[j].Trim();
                if (next.Length == 0) { j++; continue; }
                if (next.StartsWith("#", StringComparison.Ordinal)) { j++; continue; }
                if (Uri.TryCreate(masterUri, next, out var variantUri))
                {
                    options.Add((height, variantUri));
                }
                break;
            }
        }

        if (options.Count == 0)
        {
            // fallback: first non-comment
            foreach (var line in lines)
            {
                var t = line.Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) continue;
                if (Uri.TryCreate(masterUri, t, out var u))
                {
                    return Task.FromResult(u);
                }
            }

            return Task.FromResult(masterUri);
        }

        int? targetHeight = quality switch
        {
            DownloadQuality.Q1440 => 1440,
            DownloadQuality.Q1080 => 1080,
            DownloadQuality.Q720 => 720,
            _ => null
        };

        if (targetHeight is not null)
        {
            // pick closest not exceeding target if possible, else min diff
            var candidates = options.Where(o => o.Height is not null).ToList();
            if (candidates.Count > 0)
            {
                if (targetHeight is 1440 or 1080 or 720)
                {
                    var under = candidates
                        .Where(c => c.Height is not null && c.Height <= targetHeight)
                        .OrderByDescending(c => c.Height)
                        .FirstOrDefault();
                    if (under.Uri is not null)
                    {
                        return Task.FromResult(under.Uri);
                    }
                }

                return Task.FromResult(
                    candidates
                    .OrderBy(c => Math.Abs((c.Height ?? 0) - targetHeight.Value))
                    .Select(c => c.Uri)
                    .First());
            }
        }

        // best => highest resolution if we can, else first
        return Task.FromResult(
            options
            .OrderByDescending(o => o.Height ?? 0)
            .Select(o => o.Uri)
            .First());
    }

    private static bool TryGetAttr(string line, string name, [NotNullWhen(true)] out string? value)
    {
        value = null;
        // line like: #EXT-X-MAP:URI="init.mp4"
        var re = $@"{Regex.Escape(name)}=""([^""]+)""";
        var m = Regex.Match(line, re, RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return false;
        }

        value = m.Groups[1].Value;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static Uri ResolveUri(Uri baseUri, string relative)
    {
        if (Uri.TryCreate(relative, UriKind.Absolute, out var abs))
        {
            return abs;
        }

        return new Uri(baseUri, relative);
    }
}
