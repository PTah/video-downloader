using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Http;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App.Services.Hls;

internal static class HlsHttp
{
    private static HttpClient? _nonYouTubeClient;

    private static HttpClient NonYouTubeClient =>
        _nonYouTubeClient ??= CreateNonYouTubeClient();

    private static HttpClient CreateNonYouTubeClient()
    {
        var inner = new DiagnosticHttpLoggingHandler(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        });

        var c = new HttpClient(inner)
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(HttpUserAgent.Default);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        return c;
    }

    private static HttpClient ResolveClient(Uri requestUri, string? pageReferer)
    {
        if (!string.IsNullOrWhiteSpace(pageReferer) &&
            (pageReferer.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
             pageReferer.Contains("youtu.be", StringComparison.OrdinalIgnoreCase)))
        {
            // googlevideo: HlsHttp uses YouTubeSharedHttp.GooglevideoMedia + manual redirects (see SendAsyncWithGooglevideoRetryAsync).
            if (IsGooglevideoHost(requestUri))
            {
                return YouTubeSharedHttp.GooglevideoMedia;
            }

            return YouTubeSharedHttp.Shared;
        }

        return NonYouTubeClient;
    }

    public static async Task<string> GetStringAsync(
        Uri url,
        string? pageReferer,
        CancellationToken cancellationToken,
        Action<string>? diagnosticLog = null)
    {
        using var response = await SendAsyncWithGooglevideoRetryAsync(
            url,
            pageReferer,
            streamVariant: null,
            diagnosticLog,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public static async Task<byte[]> GetBytesAsync(Uri url, string? pageReferer, CancellationToken cancellationToken) =>
        await GetBytesAsync(url, pageReferer, streamVariant: null, progress: null, completedUnits: 0, totalUnits: 0, stage: "download", cancellationToken, diagnosticLog: null);

    public static async Task<byte[]> GetBytesAsync(
        Uri url,
        string? pageReferer,
        StreamVariant? streamVariant,
        IProgress<DownloadProgress>? progress,
        int completedUnits,
        int totalUnits,
        string stage,
        CancellationToken cancellationToken,
        Action<string>? diagnosticLog = null)
    {
        using var response = await SendAsyncWithGooglevideoRetryAsync(
            url,
            pageReferer,
            streamVariant,
            diagnosticLog,
            cancellationToken);

        if (!response.IsSuccessStatusCode &&
            response.StatusCode == HttpStatusCode.Forbidden &&
            IsYouTubePageReferer(pageReferer) &&
            IsGooglevideoHost(url) &&
            streamVariant is not null &&
            TryGetGooglevideoContentLength(url, out var clenTotal))
        {
            response.Dispose();
            diagnosticLog?.Invoke(
                "[Net] googlevideo 403 on full GET after redirect — retrying as bounded Range chunks on origin URL (avoids 302→403 edge)");
            return await DownloadGooglevideoByOriginRangeChunksAsync(
                url,
                pageReferer,
                streamVariant,
                clenTotal,
                progress,
                completedUnits,
                totalUnits,
                stage,
                cancellationToken,
                diagnosticLog).ConfigureAwait(false);
        }

        response.EnsureSuccessStatusCode();

        long? total = null;
        if (response.Content.Headers.ContentLength is > 0)
        {
            total = response.Content.Headers.ContentLength.Value;
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var ms = new MemoryStream(capacity: total is > 0 ? (int)total.Value : 0);

        var buffer = new byte[1024 * 64];
        long downloaded = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            downloaded += read;

            progress?.Report(new DownloadProgress(
                downloaded,
                total,
                completedUnits,
                totalUnits,
                stage));
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Bounded Range requests often stay on the first CDN host (206); full-file GET gets 302 to an edge that returns 403 for this client.
    /// </summary>
    private static bool TryGetGooglevideoContentLength(Uri url, out long length)
    {
        length = 0;
        var q = ParseQuery(url.Query);
        return q.TryGetValue("clen", out var s) && long.TryParse(s, out length) && length > 0;
    }

    private static async Task<byte[]> DownloadGooglevideoByOriginRangeChunksAsync(
        Uri originUrl,
        string? pageReferer,
        StreamVariant streamVariant,
        long totalLen,
        IProgress<DownloadProgress>? progress,
        int completedUnits,
        int totalUnits,
        string stage,
        CancellationToken cancellationToken,
        Action<string>? diagnosticLog)
    {
        // Small chunks mimic the successful "probe" (bytes=0-0) path and often avoid cross-edge redirects.
        const int chunkSize = 512 * 1024;
        var ranges = new List<(long First, long Last)>();
        for (long offset = 0; offset < totalLen; offset += chunkSize)
        {
            ranges.Add((offset, Math.Min(offset + chunkSize - 1, totalLen - 1)));
        }

        if (ranges.Count == 0)
        {
            return Array.Empty<byte>();
        }

        await using var ms = new MemoryStream(capacity: totalLen <= int.MaxValue ? (int)totalLen : 0);

        if (ranges.Count == 1)
        {
            await DownloadGooglevideoRangeToStreamAsync(
                    ms,
                    originUrl,
                    pageReferer,
                    streamVariant,
                    ranges[0].First,
                    ranges[0].Last,
                    cancellationToken,
                    diagnosticLog)
                .ConfigureAwait(false);
            progress?.Report(new DownloadProgress(ms.Length, totalLen, completedUnits, totalUnits, stage));
            return ms.ToArray();
        }

        diagnosticLog?.Invoke($"[Net] googlevideo parallel Range chunks: {ranges.Count} windows (max ~{Math.Clamp(Environment.ProcessorCount, 2, 8)} concurrent)");

        var maxParallel = Math.Clamp(Environment.ProcessorCount, 2, 8);
        using var sem = new SemaphoreSlim(maxParallel, maxParallel);
        var buffers = new byte[ranges.Count][];
        var doneBytes = 0L;

        async Task FetchOneAsync(int idx, long first, long last)
        {
            await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using var chunkMs = new MemoryStream();
                await DownloadGooglevideoRangeToStreamAsync(
                        chunkMs,
                        originUrl,
                        pageReferer,
                        streamVariant,
                        first,
                        last,
                        cancellationToken,
                        diagnosticLog)
                    .ConfigureAwait(false);
                buffers[idx] = chunkMs.ToArray();
                var n = Interlocked.Add(ref doneBytes, buffers[idx].LongLength);
                progress?.Report(new DownloadProgress(n, totalLen, completedUnits, totalUnits, stage));
            }
            finally
            {
                sem.Release();
            }
        }

        var tasks = new Task[ranges.Count];
        for (var i = 0; i < ranges.Count; i++)
        {
            var idx = i;
            var r = ranges[i];
            tasks[i] = FetchOneAsync(idx, r.First, r.Last);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        for (var i = 0; i < buffers.Length; i++)
        {
            var b = buffers[i];
            if (b is null || b.Length == 0)
            {
                throw new InvalidOperationException($"googlevideo: chunk {i} missing after parallel fetch.");
            }

            await ms.WriteAsync(b, cancellationToken).ConfigureAwait(false);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Downloads one inclusive byte range [first..last]. Retries transient CDN failures (403/429/5xx),
    /// then splits the range when googlevideo returns persistent 403 on large chunks.
    /// </summary>
    private static async Task DownloadGooglevideoRangeToStreamAsync(
        MemoryStream ms,
        Uri originUrl,
        string? pageReferer,
        StreamVariant streamVariant,
        long rangeFirst,
        long rangeLast,
        CancellationToken cancellationToken,
        Action<string>? diagnosticLog)
    {
        if (rangeFirst > rangeLast)
        {
            return;
        }

        var span = rangeLast - rangeFirst + 1;
        const long minSplitBytes = 64 * 1024;
        var maxAttempts = YouTubeHttpRuntimeConfig.MediaFragmentRetryCount;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var retryNote = attempt > 0 ? $"(chunk retry {attempt})" : null;
            using var response = await SendGooglevideoWithManualRedirectsAsync(
                    originUrl,
                    pageReferer,
                    streamVariant,
                    addRange0: false,
                    terminalNote: retryNote,
                    diagnosticLog,
                    cancellationToken,
                    rangeFirstByte: rangeFirst,
                    rangeLastByte: rangeLast)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var buffer = new byte[64 * 1024];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            var status = response.StatusCode;
            response.Dispose();

            var retryable = status is HttpStatusCode.Forbidden
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout;

            if (retryable && attempt < maxAttempts - 1)
            {
                var delayMs = Math.Min(3000, 100 * (1 << attempt));
                diagnosticLog?.Invoke(
                    $"[Net] googlevideo Range bytes={rangeFirst}-{rangeLast} → {(int)status} {status}; retry in {delayMs} ms (attempt {attempt + 1}/{maxAttempts})");
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (status == HttpStatusCode.Forbidden && span > minSplitBytes)
            {
                var mid = rangeFirst + span / 2 - 1;
                diagnosticLog?.Invoke(
                    $"[Net] googlevideo Range bytes={rangeFirst}-{rangeLast} → 403; splitting into {rangeFirst}-{mid} and {mid + 1}-{rangeLast}");
                await DownloadGooglevideoRangeToStreamAsync(
                        ms,
                        originUrl,
                        pageReferer,
                        streamVariant,
                        rangeFirst,
                        mid,
                        cancellationToken,
                        diagnosticLog)
                    .ConfigureAwait(false);
                await DownloadGooglevideoRangeToStreamAsync(
                        ms,
                        originUrl,
                        pageReferer,
                        streamVariant,
                        mid + 1,
                        rangeLast,
                        cancellationToken,
                        diagnosticLog)
                    .ConfigureAwait(false);
                return;
            }

            throw new HttpRequestException($"Response status code does not indicate success: {(int)status} ({status}).");
        }
    }

    private static HttpRequestMessage BuildGetRequest(
        Uri url,
        string? pageReferer,
        StreamVariant? streamVariant,
        bool addRange0,
        long? rangeFirstByte = null,
        long? rangeLastByte = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (TryNormalizeYouTubeMediaReferrer(pageReferer) is { } refUri)
        {
            request.Headers.Referrer = refUri;
        }
        else if (!string.IsNullOrWhiteSpace(pageReferer) && Uri.TryCreate(pageReferer, UriKind.Absolute, out var referer))
        {
            request.Headers.Referrer = referer;
        }

        ApplyYouTubeMediaHeadersIfNeeded(request, pageReferer, streamVariant);

        if (rangeFirstByte is not null && rangeLastByte is not null)
        {
            request.Headers.Range = new RangeHeaderValue(rangeFirstByte.Value, rangeLastByte.Value);
        }
        else if (addRange0)
        {
            request.Headers.Range = new RangeHeaderValue(0, null);
        }

        return request;
    }

    private static void LogDiagnosticResponse(HttpResponseMessage response, Action<string>? diagnosticLog, string? retryNote)
    {
        if (diagnosticLog is null)
        {
            return;
        }

        var host = response.RequestMessage?.RequestUri?.Host ?? "";
        if (string.IsNullOrEmpty(host))
        {
            host = "(unknown host)";
        }

        var note = string.IsNullOrEmpty(retryNote) ? "" : " " + retryNote;
        diagnosticLog($"[Net] GET {host} → {(int)response.StatusCode} {response.StatusCode}{note}");
    }

    private static async Task<HttpResponseMessage> SendAsyncWithGooglevideoRetryAsync(
        Uri url,
        string? pageReferer,
        StreamVariant? streamVariant,
        Action<string>? diagnosticLog,
        CancellationToken cancellationToken)
    {
        var useManualGooglevideo =
            IsYouTubePageReferer(pageReferer) && IsGooglevideoHost(url);

        async Task<HttpResponseMessage> SendOnceAsync(bool addRange0, string? terminalNote)
        {
            if (useManualGooglevideo)
            {
                return await SendGooglevideoWithManualRedirectsAsync(
                    url,
                    pageReferer,
                    streamVariant,
                    addRange0,
                    terminalNote,
                    diagnosticLog,
                    cancellationToken,
                    rangeFirstByte: null,
                    rangeLastByte: null).ConfigureAwait(false);
            }

            var client = ResolveClient(url, pageReferer);
            using var request = BuildGetRequest(url, pageReferer, streamVariant, addRange0);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            LogDiagnosticResponse(response, diagnosticLog, terminalNote);
            return response;
        }

        var response = await SendOnceAsync(addRange0: false, terminalNote: null).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden &&
            IsGooglevideoHost(url))
        {
            response.Dispose();
            response = await SendOnceAsync(addRange0: true, terminalNote: "(Range retry)").ConfigureAwait(false);
        }

        return response;
    }

    /// <summary>
    /// googlevideo often responds 302 to another CDN host; automatic redirect drops Range / client headers and the next hop returns 403.
    /// </summary>
    private static async Task<HttpResponseMessage> SendGooglevideoWithManualRedirectsAsync(
        Uri startUrl,
        string? pageReferer,
        StreamVariant? streamVariant,
        bool addRange0,
        string? terminalNote,
        Action<string>? diagnosticLog,
        CancellationToken cancellationToken,
        long? rangeFirstByte = null,
        long? rangeLastByte = null)
    {
        var client = YouTubeSharedHttp.GooglevideoMedia;
        var current = startUrl;

        for (var hop = 0; hop < 8; hop++)
        {
            using var request = BuildGetRequest(current, pageReferer, streamVariant, addRange0, rangeFirstByte, rangeLastByte);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var code = (int)response.StatusCode;
            if (code is >= 300 and < 400 && response.Headers.Location is { } loc)
            {
                var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                diagnosticLog?.Invoke($"[Net] googlevideo HTTP {code}: {current.Host} → {next.Host}");
                response.Dispose();
                current = next;
                continue;
            }

            LogDiagnosticResponse(response, diagnosticLog, terminalNote);
            return response;
        }

        throw new InvalidOperationException("googlevideo: exceeded redirect limit (8).");
    }

    private static bool IsGooglevideoHost(Uri url)
    {
        var host = url.Host;
        return host.Contains("googlevideo", StringComparison.OrdinalIgnoreCase) ||
               host.Contains("gvt1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "manifest.googlevideo.com", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyYouTubeMediaHeadersIfNeeded(HttpRequestMessage request, string? pageReferer, StreamVariant? streamVariant)
    {
        if (!IsYouTubePageReferer(pageReferer))
        {
            return;
        }

        var host = request.RequestUri?.Host ?? "";
        if (!host.Contains("googlevideo", StringComparison.OrdinalIgnoreCase) &&
            !host.Contains("gvt1", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(host, "manifest.googlevideo.com", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Per-request headers: avoid relying on HttpClient.DefaultRequestHeaders (shared client).
        request.Headers.Remove("Accept");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        request.Headers.TryAddWithoutValidation("Origin", "https://www.youtube.com");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "no-cors");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "video");
        // Align with HttpUserAgent (Chrome 131) — some googlevideo edges return 403 without client hints.
        request.Headers.TryAddWithoutValidation(
            "Sec-CH-UA",
            "\"Google Chrome\";v=\"131\", \"Chromium\";v=\"131\", \"Not_A Brand\";v=\"24\"");
        request.Headers.TryAddWithoutValidation("Sec-CH-UA-Mobile", "?0");
        request.Headers.TryAddWithoutValidation("Sec-CH-UA-Platform", "\"Windows\"");

        if (!string.IsNullOrWhiteSpace(streamVariant?.YouTubeVisitorData))
        {
            request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", streamVariant.YouTubeVisitorData);
        }

        TryApplyInnertubeClientHeaders(request, streamVariant);
    }

    private static void TryApplyInnertubeClientHeaders(HttpRequestMessage request, StreamVariant? streamVariant)
    {
        var ctx = streamVariant?.InnertubeClient;
        if (ctx is null || string.IsNullOrWhiteSpace(ctx.ClientName))
        {
            TryApplyInnertubeClientHeadersFromPlaybackUrl(request);
            return;
        }

        if (TryMapClientNameToHeaderId(ctx.ClientName) is { } id)
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", id.ToString());
        }

        if (!string.IsNullOrWhiteSpace(ctx.ClientVersion))
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", ctx.ClientVersion);
        }
    }

    private static void TryApplyInnertubeClientHeadersFromPlaybackUrl(HttpRequestMessage request)
    {
        var uri = request.RequestUri;
        if (uri is null)
        {
            return;
        }

        var q = ParseQuery(uri.Query);
        if (!q.TryGetValue("c", out var c) || string.IsNullOrWhiteSpace(c))
        {
            return;
        }

        if (TryMapPlaybackClientCodeToHeaderId(c) is { } id)
        {
            request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", id.ToString());
        }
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
            _ => null
        };

    private static int? TryMapPlaybackClientCodeToHeaderId(string c) =>
        c switch
        {
            "WEB" => 1,
            "MWEB" => 2,
            "ANDROID" => 3,
            "IOS" => 5,
            "TVHTML5" => 7,
            _ => null
        };

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return d;
        }

        var trimmed = query.StartsWith('?') ? query[1..] : query;
        foreach (var part in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            var k = Uri.UnescapeDataString(kv[0]);
            var v = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : "";
            if (!string.IsNullOrWhiteSpace(k) && !d.ContainsKey(k))
            {
                d[k] = v;
            }
        }

        return d;
    }

    private static bool IsYouTubePageReferer(string? pageReferer) =>
        !string.IsNullOrWhiteSpace(pageReferer) &&
        (pageReferer.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
         pageReferer.Contains("youtu.be", StringComparison.OrdinalIgnoreCase));

    /// <summary>googlevideo often accepts Referer https://www.youtube.com/watch?v=... — map youtu.be short links to that form.</summary>
    private static Uri? TryNormalizeYouTubeMediaReferrer(string? pageReferer)
    {
        if (string.IsNullOrWhiteSpace(pageReferer) || !Uri.TryCreate(pageReferer, UriKind.Absolute, out var u))
        {
            return null;
        }

        if (u.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.Length > 1)
        {
            var id = u.AbsolutePath.TrimStart('/').Split('/')[0];
            if (id.Length >= 6 &&
                Uri.TryCreate(
                    "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(id),
                    UriKind.Absolute,
                    out var watch))
            {
                return watch;
            }
        }

        if (u.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) &&
            u.AbsolutePath.Contains("/watch", StringComparison.OrdinalIgnoreCase))
        {
            return u;
        }

        return null;
    }
}
