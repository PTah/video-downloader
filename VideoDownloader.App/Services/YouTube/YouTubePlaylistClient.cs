using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Native playlist enumeration via Innertube <c>/youtubei/v1/browse</c> + continuation requests.
/// </summary>
public sealed class YouTubePlaylistClient
{
    private static readonly IReadOnlyList<Dictionary<string, object?>> ClientProfiles = BuildClientProfiles();

    public async Task<List<string>> GetWatchUrlsAsync(string playlistUrl, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        if (!TryExtractPlaylistId(playlistUrl, out var playlistId))
        {
            throw new InvalidOperationException("Could not extract playlist id from URL.");
        }

        var apiKey = await YouTubeInnertubeApiKeyProvider.GetApiKeyAsync(cancellationToken);
        var browseUrl = $"https://www.youtube.com/youtubei/v1/browse?key={Uri.EscapeDataString(apiKey)}";

        string? lastIssue = null;

        foreach (var client in ClientProfiles)
        {
            try
            {
                var ids = await EnumeratePlaylistVideoIdsAsync(browseUrl, playlistId, client, progress, cancellationToken)
                    .ConfigureAwait(false);

                if (ids.Count > 0)
                {
                    return ids.Select(ToWatchUrl).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }

                lastIssue = "browse returned no playlistVideoRenderer entries";
            }
            catch (Exception ex)
            {
                lastIssue = ex.Message;
            }
        }

        throw new NotSupportedException(
            "YouTube playlist: could not enumerate videos via Innertube browse. " +
            (lastIssue is null ? string.Empty : $"Last Innertube issue: {lastIssue}"));
    }

    private static async Task<List<string>> EnumeratePlaylistVideoIdsAsync(
        string browseUrl,
        string playlistId,
        Dictionary<string, object?> client,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var browseId = playlistId.StartsWith("VL", StringComparison.OrdinalIgnoreCase)
            ? playlistId
            : $"VL{playlistId}";

        using var first = await PostBrowseAsync(browseUrl, BuildInitialPayload(client, browseId), cancellationToken).ConfigureAwait(false);
        ThrowIfInnertubeError(first.RootElement);
        CollectPlaylistVideoIds(first.RootElement, seen, ids);
        progress?.Report(ids.Count);

        string? continuation = ExtractContinuationToken(first.RootElement);
        var guard = 0;
        while (!string.IsNullOrWhiteSpace(continuation) && guard++ < 5000)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var next = await PostBrowseAsync(
                    browseUrl,
                    BuildContinuationPayload(client, continuation),
                    cancellationToken)
                .ConfigureAwait(false);

            ThrowIfInnertubeError(next.RootElement);

            var before = ids.Count;
            CollectPlaylistVideoIds(next.RootElement, seen, ids);
            if (ids.Count != before)
            {
                progress?.Report(ids.Count);
            }

            continuation = ExtractContinuationToken(next.RootElement);
        }

        return ids;
    }

    private static Dictionary<string, object?> BuildInitialPayload(Dictionary<string, object?> client, string browseId) =>
        new()
        {
            ["context"] = new Dictionary<string, object?> { ["client"] = client },
            ["browseId"] = browseId
        };

    private static Dictionary<string, object?> BuildContinuationPayload(Dictionary<string, object?> client, string continuation) =>
        new()
        {
            ["context"] = new Dictionary<string, object?> { ["client"] = client },
            ["continuation"] = continuation
        };

    private static async Task<JsonDocument> PostBrowseAsync(
        string browseUrl,
        Dictionary<string, object?> payload,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var response = await YouTubeHttpResilience.SendWithRetriesAsync(
            YouTubeSharedHttp.Shared,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, browseUrl);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                request.Headers.Referrer = new Uri("https://www.youtube.com/");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static void CollectPlaylistVideoIds(JsonElement root, HashSet<string> seen, List<string> ids)
    {
        Walk(root, seen, ids);
    }

    private static void Walk(JsonElement el, HashSet<string> seen, List<string> ids)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
            {
                // playlistVideoRenderer.videoId
                if (el.TryGetProperty("playlistVideoRenderer", out var pvr) &&
                    pvr.ValueKind == JsonValueKind.Object &&
                    pvr.TryGetProperty("videoId", out var vidEl) &&
                    vidEl.ValueKind == JsonValueKind.String)
                {
                    var vid = vidEl.GetString();
                    if (!string.IsNullOrWhiteSpace(vid) && seen.Add(vid))
                    {
                        ids.Add(vid);
                    }
                }

                foreach (var p in el.EnumerateObject())
                {
                    Walk(p.Value, seen, ids);
                }

                break;
            }
            case JsonValueKind.Array:
            {
                foreach (var item in el.EnumerateArray())
                {
                    Walk(item, seen, ids);
                }

                break;
            }
        }
    }

    private static string? ExtractContinuationToken(JsonElement root)
    {
        string? best = null;

        WalkContinuation(root, ref best);
        if (!string.IsNullOrWhiteSpace(best))
        {
            return best;
        }

        // Fallback: scan for typical continuation token shapes anywhere in the JSON tree.
        return ScanArbitraryContinuationTokens(root);
    }

    private static void WalkContinuation(JsonElement el, ref string? best)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
            {
                if (el.TryGetProperty("continuationItemRenderer", out var cir) && cir.ValueKind == JsonValueKind.Object)
                {
                    // Typical shape:
                    // continuationEndpoint.continuationCommand.token
                    // continuationEndpoint.nextContinuationData.continuation
                    TryPickContinuationFromContinuationEndpoint(cir, ref best);
                }

                // Some responses embed continuation endpoints outside continuationItemRenderer.
                if (el.TryGetProperty("continuationEndpoint", out var ce) && ce.ValueKind == JsonValueKind.Object)
                {
                    TryPickContinuationFromContinuationEndpoint(ce, ref best);
                }

                foreach (var p in el.EnumerateObject())
                {
                    WalkContinuation(p.Value, ref best);
                }

                break;
            }
            case JsonValueKind.Array:
            {
                foreach (var item in el.EnumerateArray())
                {
                    WalkContinuation(item, ref best);
                }

                break;
            }
        }
    }

    private static void TryPickContinuationFromContinuationEndpoint(JsonElement continuationItemRenderer, ref string? best)
    {
        if (!continuationItemRenderer.TryGetProperty("continuationEndpoint", out var ce) || ce.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (ce.TryGetProperty("continuationCommand", out var cc) && cc.ValueKind == JsonValueKind.Object &&
            cc.TryGetProperty("token", out var tok) && tok.ValueKind == JsonValueKind.String)
        {
            var t = tok.GetString();
            if (!string.IsNullOrWhiteSpace(t))
            {
                best = t;
                return;
            }
        }

        if (ce.TryGetProperty("nextContinuationData", out var ncd) && ncd.ValueKind == JsonValueKind.Object &&
            ncd.TryGetProperty("continuation", out var c2) && c2.ValueKind == JsonValueKind.String)
        {
            var t = c2.GetString();
            if (!string.IsNullOrWhiteSpace(t))
            {
                best = t;
            }
        }
    }

    private static string? ScanArbitraryContinuationTokens(JsonElement root)
    {
        string? found = null;
        ScanTokensWalk(root, ref found);
        return found;
    }

    private static void ScanTokensWalk(JsonElement el, ref string? found)
    {
        if (!string.IsNullOrWhiteSpace(found))
        {
            return;
        }

        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
            {
                foreach (var p in el.EnumerateObject())
                {
                    if (string.Equals(p.Name, "continuationCommand", StringComparison.OrdinalIgnoreCase) &&
                        p.Value.ValueKind == JsonValueKind.Object &&
                        p.Value.TryGetProperty("token", out var tok) &&
                        tok.ValueKind == JsonValueKind.String)
                    {
                        var t = tok.GetString();
                        if (!string.IsNullOrWhiteSpace(t))
                        {
                            found = t;
                            return;
                        }
                    }

                    if (string.Equals(p.Name, "nextContinuationData", StringComparison.OrdinalIgnoreCase) &&
                        p.Value.ValueKind == JsonValueKind.Object &&
                        p.Value.TryGetProperty("continuation", out var c2) &&
                        c2.ValueKind == JsonValueKind.String)
                    {
                        var t = c2.GetString();
                        if (!string.IsNullOrWhiteSpace(t))
                        {
                            found = t;
                            return;
                        }
                    }

                    ScanTokensWalk(p.Value, ref found);
                    if (!string.IsNullOrWhiteSpace(found))
                    {
                        return;
                    }
                }

                break;
            }
            case JsonValueKind.Array:
            {
                foreach (var item in el.EnumerateArray())
                {
                    ScanTokensWalk(item, ref found);
                    if (!string.IsNullOrWhiteSpace(found))
                    {
                        return;
                    }
                }

                break;
            }
        }
    }

    private static void ThrowIfInnertubeError(JsonElement root)
    {
        // Common shapes:
        // - alerts[].alertRenderer.simpleText / runs
        // - error.message
        var messages = new List<string>();

        TryCollectAlerts(root, messages);
        if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object &&
            err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
        {
            var m = msg.GetString();
            if (!string.IsNullOrWhiteSpace(m))
            {
                messages.Add(m);
            }
        }

        if (messages.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException("YouTube playlist browse failed: " + string.Join(" | ", messages));
    }

    private static void TryCollectAlerts(JsonElement el, List<string> messages)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
            {
                if (el.TryGetProperty("alertRenderer", out var ar) && ar.ValueKind == JsonValueKind.Object)
                {
                    if (ar.TryGetProperty("text", out var textEl))
                    {
                        var txt = ExtractRunsText(textEl);
                        if (!string.IsNullOrWhiteSpace(txt))
                        {
                            messages.Add(txt);
                        }
                    }
                }

                foreach (var p in el.EnumerateObject())
                {
                    TryCollectAlerts(p.Value, messages);
                }

                break;
            }
            case JsonValueKind.Array:
            {
                foreach (var item in el.EnumerateArray())
                {
                    TryCollectAlerts(item, messages);
                }

                break;
            }
        }
    }

    private static string? ExtractRunsText(JsonElement textEl)
    {
        if (textEl.ValueKind == JsonValueKind.String)
        {
            return textEl.GetString();
        }

        if (textEl.ValueKind == JsonValueKind.Object &&
            textEl.TryGetProperty("simpleText", out var st) &&
            st.ValueKind == JsonValueKind.String)
        {
            return st.GetString();
        }

        if (textEl.ValueKind == JsonValueKind.Object &&
            textEl.TryGetProperty("runs", out var runs) &&
            runs.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var r in runs.EnumerateArray())
            {
                if (r.ValueKind == JsonValueKind.Object &&
                    r.TryGetProperty("text", out var t) &&
                    t.ValueKind == JsonValueKind.String)
                {
                    sb.Append(t.GetString());
                }
            }

            var s = sb.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        return null;
    }

    private static bool TryExtractPlaylistId(string inputUrl, out string playlistId)
    {
        playlistId = string.Empty;

        if (!Uri.TryCreate(inputUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var hostOk =
            uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);

        if (!hostOk)
        {
            return false;
        }

        var q = uri.Query;
        var mList = Regex.Match(q, @"[?&]list=(?<id>[0-9A-Za-z_-]{10,})", RegexOptions.CultureInvariant);
        if (mList.Success)
        {
            playlistId = mList.Groups["id"].Value;
            return true;
        }

        // https://www.youtube.com/playlist?list=...
        if (q.Contains("list=", StringComparison.OrdinalIgnoreCase))
        {
            var parts = QueryHelpers.ParseQuery(q);
            if (parts.TryGetValue("list", out var listVals))
            {
                var v = listVals.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(v))
                {
                    playlistId = v!;
                    return true;
                }
            }
        }

        return false;
    }

    private static string ToWatchUrl(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    private static List<Dictionary<string, object?>> BuildClientProfiles()
    {
        // Keep in sync with YouTubePlayerClient / current Innertube expectations.
        return new List<Dictionary<string, object?>>
        {
            new()
            {
                ["clientName"] = "WEB",
                ["clientVersion"] = "2.20260708.00.00",
                ["hl"] = "en",
                ["gl"] = "US"
            },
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
            }
        };
    }

    private static class QueryHelpers
    {
        public static Dictionary<string, List<string>> ParseQuery(string query)
        {
            var dict = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(query))
            {
                return dict;
            }

            var trimmed = query.StartsWith('?') ? query[1..] : query;
            foreach (var chunk in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = chunk.IndexOf('=');
                string key;
                string val;
                if (idx < 0)
                {
                    key = Uri.UnescapeDataString(chunk);
                    val = string.Empty;
                }
                else
                {
                    key = Uri.UnescapeDataString(chunk[..idx]);
                    val = Uri.UnescapeDataString(chunk[(idx + 1)..]);
                }

                if (!dict.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    dict[key] = list;
                }

                list.Add(val);
            }

            return dict;
        }
    }
}
