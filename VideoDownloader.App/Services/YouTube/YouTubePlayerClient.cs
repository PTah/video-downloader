using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Http;

namespace VideoDownloader.App.Services.YouTube;

public sealed class YouTubePlayerClient
{
    /// <summary>Stop trying alternate Innertube clients after this many failed CDN probes.</summary>
    private const int MaxStreamProbeFailuresAcrossClients = 5;

    private static readonly IReadOnlyList<Dictionary<string, object?>> BaseClientProfiles = BuildClientProfiles();

    public async Task<VideoMetadata> GetMetadataAsync(
        string videoId,
        CancellationToken cancellationToken,
        Action<string>? log = null,
        Uri? watchPageUrl = null,
        DownloadQuality downloadQuality = DownloadQuality.Best)
    {
        var pageUrl = watchPageUrl ?? new Uri($"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}");
        var html = await YouTubeInnertubeApiKeyProvider.GetWatchHtmlAsync(cancellationToken, log, videoId).ConfigureAwait(false);
        var apiKey = YouTubeInnertubeApiKeyProvider.ExtractApiKey(html);
        var pageVisitorData = YouTubeWatchPageParser.TryExtractVisitorData(html);
        var playerUrl = $"https://www.youtube.com/youtubei/v1/player?key={Uri.EscapeDataString(apiKey)}";

        string? lastIssue = null;
        var streamProbeFailures = new[] { 0 };

        if (YouTubeWatchPageParser.TryExtractInitialPlayerJson(html, out var initialJson))
        {
            log?.Invoke("[Net] Found ytInitialPlayerResponse in watch HTML.");
            try
            {
                using var initialDoc = JsonDocument.Parse(initialJson);
                var fromHtml = await TryResolveFromPlayerRootAsync(
                    initialDoc.RootElement,
                    videoId,
                    pageUrl,
                    downloadQuality,
                    "ytInitialPlayerResponse",
                    log,
                    cancellationToken,
                    clientContext: null,
                    streamProbeFailures,
                    pageVisitorData).ConfigureAwait(false);
                if (fromHtml is not null)
                {
                    return fromHtml;
                }
            }
            catch (Exception ex)
            {
                lastIssue = ex.Message;
                log?.Invoke($"[Net] ytInitialPlayerResponse: {ex.Message}");
            }
        }

        log?.Invoke("[Net] POST www.youtube.com/youtubei/v1/player (Innertube; trying clients in order)");

        var profiles = YouTubeInnertubeGeoBypass.BuildEffectiveClientProfiles(
            BaseClientProfiles,
            YouTubeHttpRuntimeConfig.GeoBypassEnabled,
            YouTubeHttpRuntimeConfig.GeoBypassCountriesCsv);

        if (YouTubeHttpRuntimeConfig.GeoBypassEnabled && profiles.Count > BaseClientProfiles.Count)
        {
            log?.Invoke($"[Net] Geo-bypass: Innertube profile variants = {profiles.Count} (expanded regions).");
        }

        foreach (var client in profiles)
        {
            var label = DescribeClient(client);
            try
            {
                log?.Invoke($"[Net] Player client: {label}");
                using var doc = await PostPlayerDocumentAsync(playerUrl, videoId, client, label, pageVisitorData, log, cancellationToken)
                    .ConfigureAwait(false);
                var resolved = await TryResolveFromPlayerRootAsync(
                    doc.RootElement,
                    videoId,
                    pageUrl,
                    downloadQuality,
                    label,
                    log,
                    cancellationToken,
                    TryExtractClientContext(client),
                    streamProbeFailures,
                    pageVisitorData).ConfigureAwait(false);
                if (resolved is not null)
                {
                    return resolved;
                }

                lastIssue = "client returned no usable streams";
            }
            catch (Exception ex)
            {
                lastIssue = ex.Message;
                log?.Invoke($"[Net] error ({label}): {ex.Message}");
            }
        }

        var msg =
            "YouTube: could not resolve streams via Innertube clients. " +
            (lastIssue is null ? string.Empty : $"Last Innertube issue: {lastIssue}");
        throw new NotSupportedException(YouTubePlaybackHints.AppendUserHints(msg, lastIssue));
    }

    private async Task<VideoMetadata?> TryResolveFromPlayerRootAsync(
        JsonElement root,
        string videoId,
        Uri pageUrl,
        DownloadQuality downloadQuality,
        string sourceLabel,
        Action<string>? log,
        CancellationToken cancellationToken,
        YouTubeInnertubeClientContext? clientContext,
        int[] streamProbeFailures,
        string? pageVisitorData)
    {
        if (!IsPlayable(root, out var reason))
        {
            log?.Invoke($"[Net] → playability ({sourceLabel}): {reason ?? "not OK"}");
            return null;
        }

        var title = ReadTitle(root);
        if (!root.TryGetProperty("streamingData", out var streaming) || streaming.ValueKind != JsonValueKind.Object)
        {
            log?.Invoke($"[Net] → no streamingData ({sourceLabel})");
            return null;
        }

        var visitorData = TryExtractVisitorData(root) ?? pageVisitorData;
        if (!TryBuildVariants(streaming, clientContext, visitorData, out var variants) || variants.Count == 0)
        {
            log?.Invoke($"[Net] → no direct stream URLs ({sourceLabel})");
            return null;
        }

        if (!await ProbeVariantAsync(
                videoId,
                title,
                variants,
                pageUrl,
                downloadQuality,
                log,
                cancellationToken).ConfigureAwait(false))
        {
            streamProbeFailures[0]++;
            log?.Invoke($"[Net] → stream probe failed ({sourceLabel})");
            if (streamProbeFailures[0] >= MaxStreamProbeFailuresAcrossClients)
            {
                var probeMsg =
                    "YouTube: googlevideo CDN probe failed repeatedly (timeouts, 403, or blocked). "
                    + "Innertube returned stream URLs but they were not reachable from this PC — check firewall, VPN, or DNS.";
                throw new NotSupportedException(YouTubePlaybackHints.AppendUserHints(probeMsg, "stream probe failed"));
            }

            return null;
        }

        log?.Invoke($"[Net] Streams resolved with {sourceLabel}");
        return new VideoMetadata(videoId, title, variants);
    }

    private static string DescribeClient(Dictionary<string, object?> client)
    {
        if (!client.TryGetValue("clientName", out var nameObj) || nameObj is not string name)
        {
            return "?";
        }

        if (!client.TryGetValue("clientVersion", out var verObj) || verObj is not string ver || string.IsNullOrWhiteSpace(ver))
        {
            return AppendGlSuffix(name, client);
        }

        return AppendGlSuffix($"{name} {ver}", client);
    }

    private static string AppendGlSuffix(string label, Dictionary<string, object?> client)
    {
        if (client.TryGetValue("gl", out var glObj) && glObj is string gl && !string.IsNullOrWhiteSpace(gl))
        {
            return $"{label} gl={gl}";
        }

        return label;
    }

    private static List<Dictionary<string, object?>> BuildClientProfiles()
    {
        // Keep clientName / clientVersion / header ids aligned with current youtubei behavior
        // (see yt-dlp INNERTUBE_CLIENTS — stale versions get "not supported" from playabilityStatus).
        return new List<Dictionary<string, object?>>
        {
            new()
            {
                ["clientName"] = "VISIONOS",
                ["clientVersion"] = "1.02",
                ["deviceMake"] = "Apple",
                ["deviceModel"] = "RealityDevice17,1",
                ["userAgent"] =
                    "Mozilla/5.0 (Macintosh; Intel Mac OS X 15_7_3) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15",
                ["osName"] = "visionOS",
                ["osVersion"] = "26.5.23O471"
            },
            new()
            {
                ["clientName"] = "TVHTML5",
                ["clientVersion"] = "5.20260707",
                ["deviceMake"] = "Samsung",
                ["deviceModel"] = "UKS9800",
                ["userAgent"] =
                    "Mozilla/5.0 (SMART-TV; Linux; Tizen 2.4.0) AppleWebKit/538.1 (KHTML, like Gecko) Version/2.4.0 TV Safari/538.1",
                ["osName"] = "Tizen",
                ["osVersion"] = "2.4.0"
            },
            new()
            {
                ["clientName"] = "WEB",
                ["clientVersion"] = "2.20260708.00.00",
                ["hl"] = "en",
                ["gl"] = "US"
            },
            new()
            {
                ["clientName"] = "MWEB",
                ["clientVersion"] = "2.20260708.05.00",
                ["hl"] = "en",
                ["userAgent"] =
                    "Mozilla/5.0 (iPad; CPU OS 16_7_10 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Mobile/15E148 Safari/604.1,gzip(gfe)"
            },
            new()
            {
                ["clientName"] = "ANDROID",
                ["clientVersion"] = "21.26.364",
                ["androidSdkVersion"] = 30,
                ["userAgent"] = "com.google.android.youtube/21.26.364 (Linux; U; Android 11) gzip",
                ["osName"] = "Android",
                ["osVersion"] = "11"
            },
            new()
            {
                ["clientName"] = "IOS",
                ["clientVersion"] = "21.26.4",
                ["deviceMake"] = "Apple",
                ["deviceModel"] = "iPhone16,2",
                ["userAgent"] = "com.google.ios.youtube/21.26.4 (iPhone16,2; U; CPU iOS 18_3_2 like Mac OS X;)",
                ["osName"] = "iPhone",
                ["osVersion"] = "18.3.2.22D82"
            },
            new()
            {
                ["clientName"] = "WEB_EMBEDDED_PLAYER",
                ["clientVersion"] = "2.20260708.00.00"
            },
            new()
            {
                ["clientName"] = "TVHTML5_SIMPLY",
                ["clientVersion"] = "1.0"
            },
            // Legacy name still used in some stream URLs; keep as last resort.
            new()
            {
                ["clientName"] = "TVHTML5_SIMPLY_EMBEDDED_PLAYER",
                ["clientVersion"] = "2.0"
            }
        };
    }

    private static async Task<JsonDocument> PostPlayerDocumentAsync(
        string playerUrl,
        string videoId,
        Dictionary<string, object?> client,
        string clientLabel,
        string? visitorData,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        var clientPayload = new Dictionary<string, object?>(client);
        if (!string.IsNullOrWhiteSpace(visitorData) && !clientPayload.ContainsKey("visitorData"))
        {
            clientPayload["visitorData"] = visitorData;
        }

        var payload = new Dictionary<string, object?>
        {
            ["context"] = new Dictionary<string, object?> { ["client"] = clientPayload },
            ["videoId"] = videoId,
            ["contentCheckOk"] = true,
            ["racyCheckOk"] = true
        };

        var json = JsonSerializer.Serialize(payload);
        using var response = await YouTubeHttpResilience.SendWithRetriesAsync(
            YouTubeSharedHttp.Shared,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, playerUrl);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                request.Headers.Referrer = new Uri("https://www.youtube.com/");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.TryAddWithoutValidation("Origin", "https://www.youtube.com");
                if (client.TryGetValue("clientName", out var cnObj) && cnObj is string cn &&
                    TryMapClientNameToHeaderId(cn) is { } clientHeaderId)
                {
                    request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", clientHeaderId.ToString());
                }

                if (client.TryGetValue("clientVersion", out var cvObj) && cvObj is string cv &&
                    !string.IsNullOrWhiteSpace(cv))
                {
                    request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", cv);
                }

                if (client.TryGetValue("userAgent", out var uaObj) && uaObj is string ua &&
                    !string.IsNullOrWhiteSpace(ua))
                {
                    request.Headers.Remove("User-Agent");
                    request.Headers.TryAddWithoutValidation("User-Agent", ua);
                }

                if (!string.IsNullOrWhiteSpace(visitorData))
                {
                    request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", visitorData);
                }

                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        var host = response.RequestMessage?.RequestUri?.Host ?? "www.youtube.com";
        log?.Invoke($"[Net] POST {host}/youtubei/v1/player → HTTP {(int)response.StatusCode} {response.StatusCode} ({clientLabel})");

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static bool IsPlayable(JsonElement root, out string? reason)
    {
        reason = null;
        if (!root.TryGetProperty("playabilityStatus", out var ps) || ps.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        if (!ps.TryGetProperty("status", out var st) || st.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        var status = st.GetString() ?? "";
        if (string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (ps.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String)
        {
            reason = $"{status}: {r.GetString()}";
        }
        else
        {
            reason = status;
        }

        return false;
    }

    private static string ReadTitle(JsonElement root)
    {
        if (root.TryGetProperty("videoDetails", out var vd) &&
            vd.TryGetProperty("title", out var titleEl) &&
            titleEl.ValueKind == JsonValueKind.String)
        {
            return titleEl.GetString() ?? "youtube_video";
        }

        return "youtube_video";
    }

    private static string? TryExtractVisitorData(JsonElement root)
    {
        if (!root.TryGetProperty("responseContext", out var rc) || rc.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!rc.TryGetProperty("visitorData", out var vd) || vd.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var s = vd.GetString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static YouTubeInnertubeClientContext? TryExtractClientContext(Dictionary<string, object?> client)
    {
        if (!client.TryGetValue("clientName", out var nameObj) || nameObj is not string clientName)
        {
            return null;
        }

        var version = client.TryGetValue("clientVersion", out var vObj) && vObj is string cv ? cv : "";
        int? androidSdk = client.TryGetValue("androidSdkVersion", out var sdkObj) && sdkObj is int sdk ? sdk : null;
        var os = client.TryGetValue("osVersion", out var osObj) && osObj is string osv ? osv : null;
        return new YouTubeInnertubeClientContext(clientName, version, androidSdk, os);
    }

    private static bool TryBuildVariants(
        JsonElement streaming,
        YouTubeInnertubeClientContext? clientContext,
        string? visitorData,
        out List<StreamVariant> variants)
    {
        variants = new List<StreamVariant>();

        Uri? bestProgressiveUrl = null;
        int? bestProgressiveHeight = null;

        if (streaming.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formats.EnumerateArray())
            {
                if (!TryGetProgressiveMp4(f, out var progressiveUrl, out var height))
                {
                    continue;
                }

                if (bestProgressiveUrl is null || (height ?? 0) > (bestProgressiveHeight ?? 0))
                {
                    bestProgressiveUrl = progressiveUrl;
                    bestProgressiveHeight = height;
                }
            }
        }

        if (bestProgressiveUrl is not null)
        {
            variants.Add(new StreamVariant("progressive", bestProgressiveHeight, bestProgressiveUrl, "progressive", null, clientContext, visitorData));
        }

        if (streaming.TryGetProperty("adaptiveFormats", out var adaptive) && adaptive.ValueKind == JsonValueKind.Array)
        {
            var bestVideo = PickBestDashVideoMp4(adaptive);
            var bestAudio = PickBestDashAudioM4A(adaptive);

            if (bestVideo is not null)
            {
                variants.Add(new StreamVariant(
                    $"dash_video_{bestVideo.Value.Height?.ToString() ?? "unk"}",
                    bestVideo.Value.Height,
                    bestVideo.Value.Url,
                    "dash_video",
                    bestVideo.Value.BitrateKbps,
                    clientContext,
                    visitorData));
            }

            if (bestAudio is not null)
            {
                variants.Add(new StreamVariant(
                    "dash_audio_m4a",
                    null,
                    bestAudio.Value.Url,
                    "dash_audio",
                    bestAudio.Value.BitrateKbps,
                    clientContext,
                    visitorData));
            }
        }

        return variants.Count > 0;
    }

    private static (Uri Url, int? Height, int? BitrateKbps)? PickBestDashVideoMp4(JsonElement adaptiveFormats)
    {
        (Uri u, int? h, int br, int codecRank)? best = null;

        foreach (var f in adaptiveFormats.EnumerateArray())
        {
            if (!f.TryGetProperty("mimeType", out var mimeEl) || mimeEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var mime = mimeEl.GetString() ?? "";
            if (!mime.Contains("video/mp4", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!f.TryGetProperty("url", out var urlEl) || urlEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var urlText = urlEl.GetString();
            if (string.IsNullOrWhiteSpace(urlText) || !Uri.TryCreate(urlText, UriKind.Absolute, out var u))
            {
                continue;
            }

            int? h = null;
            if (f.TryGetProperty("height", out var hEl) && hEl.ValueKind == JsonValueKind.Number && hEl.TryGetInt32(out var hh))
            {
                h = hh;
            }

            var br = TryGetBitrateKbps(f) ?? 0;
            var codecRank = VideoCodecRank(mime);

            if (best is null ||
                (h ?? 0) > (best.Value.h ?? 0) ||
                ((h ?? 0) == (best.Value.h ?? 0) && codecRank > best.Value.codecRank) ||
                ((h ?? 0) == (best.Value.h ?? 0) && codecRank == best.Value.codecRank && br > best.Value.br))
            {
                best = (u, h, br, codecRank);
            }
        }

        if (best is null)
        {
            return null;
        }

        return (best.Value.u, best.Value.h, best.Value.br == 0 ? null : best.Value.br);
    }

    private static int VideoCodecRank(string mime)
    {
        var m = mime.ToLowerInvariant();
        if (m.Contains("avc1", StringComparison.Ordinal) || m.Contains("avc3", StringComparison.Ordinal))
        {
            return 3;
        }

        if (m.Contains("hev1", StringComparison.Ordinal) || m.Contains("hvc1", StringComparison.Ordinal))
        {
            return 2;
        }

        if (m.Contains("av01", StringComparison.Ordinal))
        {
            return 1;
        }

        return 0;
    }

    private static (Uri Url, int? BitrateKbps)? PickBestDashAudioM4A(JsonElement adaptiveFormats)
    {
        (Uri u, int br, bool isAac)? best = null;

        foreach (var f in adaptiveFormats.EnumerateArray())
        {
            if (!f.TryGetProperty("mimeType", out var mimeEl) || mimeEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var mime = mimeEl.GetString() ?? "";
            if (!mime.Contains("audio/mp4", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isAac = mime.Contains("mp4a", StringComparison.OrdinalIgnoreCase);

            if (!f.TryGetProperty("url", out var urlEl) || urlEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var urlText = urlEl.GetString();
            if (string.IsNullOrWhiteSpace(urlText) || !Uri.TryCreate(urlText, UriKind.Absolute, out var u))
            {
                continue;
            }

            var br = TryGetBitrateKbps(f) ?? 0;
            if (best is null ||
                (isAac && !best.Value.isAac) ||
                (isAac == best.Value.isAac && br > best.Value.br))
            {
                best = (u, br, isAac);
            }
        }

        if (best is null)
        {
            return null;
        }

        return (best.Value.u, best.Value.br == 0 ? null : best.Value.br);
    }

    private static int? TryGetBitrateKbps(JsonElement f)
    {
        if (f.TryGetProperty("averageBitrate", out var ab) && ab.ValueKind == JsonValueKind.Number && ab.TryGetInt32(out var abr))
        {
            return abr / 1000;
        }

        if (f.TryGetProperty("bitrate", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var br))
        {
            return br > 10_000 ? br / 1000 : br;
        }

        return null;
    }

    private static bool TryGetProgressiveMp4(JsonElement format, out Uri url, out int? height)
    {
        url = null!;
        height = null;

        var mime = format.TryGetProperty("mimeType", out var mimeEl) && mimeEl.ValueKind == JsonValueKind.String
            ? mimeEl.GetString() ?? ""
            : "";

        if (!mime.Contains("video/mp4", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var looksProgressive =
            mime.Contains("mp4a", StringComparison.OrdinalIgnoreCase) ||
            mime.Contains("audio", StringComparison.OrdinalIgnoreCase);

        if (!looksProgressive)
        {
            return false;
        }

        if (!format.TryGetProperty("url", out var urlEl) || urlEl.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var urlText = urlEl.GetString();
        if (string.IsNullOrWhiteSpace(urlText) || !Uri.TryCreate(urlText, UriKind.Absolute, out var u))
        {
            return false;
        }

        if (format.TryGetProperty("height", out var hEl) && hEl.ValueKind == JsonValueKind.Number && hEl.TryGetInt32(out var h))
        {
            height = h;
        }

        url = u;
        return true;
    }

    private static async Task<bool> ProbeVariantAsync(
        string videoId,
        string title,
        IReadOnlyList<StreamVariant> variants,
        Uri watchPageUrl,
        DownloadQuality downloadQuality,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        if (variants.Count == 0)
        {
            return false;
        }

        StreamVariant candidate;
        try
        {
            // Must match <see cref="SmartDownloadEngine"/> + <see cref="YouTubeMetadataNarrower"/> — probing progressive while we later download DASH caused false 206 + real 403.
            var meta = new VideoMetadata(videoId, title, variants);
            var narrowReq = new DownloadRequest(
                watchPageUrl.ToString(),
                ".",
                null,
                downloadQuality,
                false,
                false);
            var narrowed = YouTubeMetadataNarrower.Narrow(narrowReq, meta);
            if (narrowed.Variants.Count == 0)
            {
                log?.Invoke("[Net] → probe: narrowed to zero variants");
                return false;
            }

            candidate = narrowed.Variants[0];
        }
        catch (Exception ex)
        {
            log?.Invoke($"[Net] → probe: narrow failed: {ex.Message}");
            return false;
        }

        if (await ProbeOneVariantAsync(candidate, watchPageUrl, log, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // DASH probe can stall while progressive (same Innertube response) still answers quickly — accept client if progressive works.
        if (string.Equals(candidate.Role, "dash_video", StringComparison.OrdinalIgnoreCase))
        {
            var prog = variants.FirstOrDefault(v =>
                string.Equals(v.Role, "progressive", StringComparison.OrdinalIgnoreCase));
            if (prog is not null &&
                !Equals(prog.ManifestUri, candidate.ManifestUri) &&
                await ProbeOneVariantAsync(prog, watchPageUrl, log, cancellationToken).ConfigureAwait(false))
            {
                log?.Invoke("[Net] → probe: DASH target slow/failed; progressive probe OK — continuing with this Innertube client");
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> ProbeOneVariantAsync(
        StreamVariant candidate,
        Uri watchPageUrl,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        var probeHost = candidate.ManifestUri.Host;
        log?.Invoke(
            $"[Net] GET {probeHost} (stream probe: {candidate.Role}, Range: bytes=0-0, max {YouTubeHttpRuntimeConfig.StreamProbeAttemptTimeout.TotalSeconds:0}s)");

        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeCts.CancelAfter(YouTubeHttpRuntimeConfig.StreamProbeAttemptTimeout);

            var referer = CoerceYouTubeWatchReferrer(watchPageUrl);

            using var resp = await YouTubeHttpResilience.SendWithRetriesAsync(
                YouTubeSharedHttp.Shared,
                () =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, candidate.ManifestUri);
                    req.Headers.Referrer = referer;
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
                    req.Headers.Range = new RangeHeaderValue(0, 0);
                    req.Headers.TryAddWithoutValidation("Origin", "https://www.youtube.com");

                    if (candidate.InnertubeClient is { } ctx)
                    {
                        if (TryMapClientNameToHeaderId(ctx.ClientName) is { } id)
                        {
                            req.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", id.ToString());
                        }

                        if (!string.IsNullOrWhiteSpace(ctx.ClientVersion))
                        {
                            req.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", ctx.ClientVersion);
                        }
                    }

                    return req;
                },
                HttpCompletionOption.ResponseHeadersRead,
                probeCts.Token).ConfigureAwait(false);

            var code = (int)resp.StatusCode;
            log?.Invoke($"[Net] GET {probeHost} → HTTP {code} {resp.StatusCode}");
            return code >= 200 && code < 300;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            log?.Invoke(
                $"[Net] GET {probeHost} (probe) timed out after {YouTubeHttpRuntimeConfig.StreamProbeAttemptTimeout.TotalSeconds:0}s (CDN unreachable or throttled)");
            return false;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[Net] GET {probeHost} (probe) failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Align with <c>HlsHttp</c> — youtu.be should referer as <c>https://www.youtube.com/watch?v=…</c> for googlevideo.</summary>
    private static Uri CoerceYouTubeWatchReferrer(Uri watchPageUrl)
    {
        if (watchPageUrl.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) &&
            watchPageUrl.AbsolutePath.Length > 1)
        {
            var id = watchPageUrl.AbsolutePath.TrimStart('/').Split('/')[0];
            if (id.Length >= 6 &&
                Uri.TryCreate(
                    "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(id),
                    UriKind.Absolute,
                    out var canonical))
            {
                return canonical;
            }
        }

        return watchPageUrl;
    }

    private static int? TryMapClientNameToHeaderId(string clientName) =>
        clientName switch
        {
            "WEB" => 1,
            "MWEB" => 2,
            "ANDROID" => 3,
            "IOS" => 5,
            "TVHTML5" => 7,
            "WEB_EMBEDDED_PLAYER" => 56,
            "TVHTML5_SIMPLY" => 75,
            "TVHTML5_SIMPLY_EMBEDDED_PLAYER" => 7,
            "VISIONOS" => 101,
            _ => null
        };
}
