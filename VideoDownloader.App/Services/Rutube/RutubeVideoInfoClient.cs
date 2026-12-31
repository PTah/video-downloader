using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services.Http;

namespace VideoDownloader.App.Services.Rutube;

public sealed class RutubeVideoInfoClient
{
    private static HttpClient? _http;

    private static HttpClient Http => _http ??= CreateHttp();

    private static HttpClient CreateHttp()
    {
        var inner = new DiagnosticHttpLoggingHandler(new HttpClientHandler
        {
            AllowAutoRedirect = true,
        });

        var c = new HttpClient(inner)
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(HttpUserAgent.Default);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return c;
    }

    public static async Task<VideoMetadata> GetMetadataAsync(
        string videoId,
        Uri pageUrl,
        CancellationToken cancellationToken)
    {
        // Public-ish JSON with metadata/title.
        var videoApi = new Uri($"https://rutube.ru/api/video/{Uri.EscapeDataString(videoId)}/?format=json");
        using var videoDoc = await GetJsonDocumentAsync(videoApi, cancellationToken);
        var root = videoDoc.RootElement;

        var title = root.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
            ? (titleEl.GetString() ?? $"rutube_{videoId}")
            : $"rutube_{videoId}";

        if (!TryFindM3U8Url(root, out var m3u8Text))
        {
            // RuTube often exposes stream URLs via play/options endpoint, not via api/video.
            var optionsApi = new Uri($"https://rutube.ru/api/play/options/{Uri.EscapeDataString(videoId)}/");
            using var optionsDoc = await GetJsonDocumentAsync(optionsApi, cancellationToken);
            if (!TryFindM3U8Url(optionsDoc.RootElement, out m3u8Text))
            {
                throw new InvalidOperationException("Could not find an m3u8 URL in RuTube API responses.");
            }
        }

        if (!Uri.TryCreate(m3u8Text, UriKind.Absolute, out var m3u8Uri))
        {
            throw new InvalidOperationException($"Invalid m3u8 URL: {m3u8Text}");
        }

        // Single manifest URL for now; quality selection is handled in HLS layer.
        var variants = new List<StreamVariant>
        {
            new("hls", null, m3u8Uri, "hls", null)
        };

        return new VideoMetadata(videoId, title, variants);
    }

    private static async Task<JsonDocument> GetJsonDocumentAsync(Uri api, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, api);
        // Referer helps some WAF/anti-scraping layers.
        request.Headers.Referrer = new Uri("https://rutube.ru/");

        using var response = await Http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static bool TryFindM3U8Url(JsonElement element, out string value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                // JsonElementProperty.NameEquals in .NET has no StringComparison overload; compare manually.
                foreach (var p in element.EnumerateObject())
                {
                    if (string.Equals(p.Name, "m3u8", StringComparison.OrdinalIgnoreCase) &&
                        p.Value.ValueKind == JsonValueKind.String)
                    {
                        var s = p.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(s) && s.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                        {
                            value = s;
                            return true;
                        }
                    }

                    if (TryFindM3U8Url(p.Value, out var nested))
                    {
                        value = nested;
                        return true;
                    }
                }
                break;
            }
            case JsonValueKind.Array:
            {
                foreach (var item in element.EnumerateArray())
                {
                    if (TryFindM3U8Url(item, out var nested))
                    {
                        value = nested;
                        return true;
                    }
                }
                break;
            }
            case JsonValueKind.String:
            {
                var s = element.GetString();
                if (!string.IsNullOrWhiteSpace(s) &&
                    s.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    s.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                {
                    value = s;
                    return true;
                }
                break;
            }
        }

        value = string.Empty;
        return false;
    }
}
