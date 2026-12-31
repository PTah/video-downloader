using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace VideoDownloader.App.Services.YouTube;

public static class YouTubeInnertubeApiKeyProvider
{
    /// <param name="watchPageVideoId">Any valid watch page id (key is global); defaults to <see cref="YouTubeNativeCookieProbe.TestVideoId"/> so logs match real downloads.</param>
    public static async Task<string> GetApiKeyAsync(
        CancellationToken cancellationToken,
        Action<string>? log = null,
        string? watchPageVideoId = null)
    {
        var vid = string.IsNullOrWhiteSpace(watchPageVideoId)
            ? YouTubeNativeCookieProbe.TestVideoId
            : watchPageVideoId.Trim();

        var html = await GetWatchHtmlAsync(cancellationToken, log, vid).ConfigureAwait(false);
        return ExtractApiKey(html);
    }

    public static async Task<string> GetWatchHtmlAsync(
        CancellationToken cancellationToken,
        Action<string>? log = null,
        string? watchPageVideoId = null)
    {
        var vid = string.IsNullOrWhiteSpace(watchPageVideoId)
            ? YouTubeNativeCookieProbe.TestVideoId
            : watchPageVideoId.Trim();

        log?.Invoke($"[Net] GET www.youtube.com/watch?v={vid} (read INNERTUBE_API_KEY from HTML)");

        var watchUri = new Uri($"https://www.youtube.com/watch?v={Uri.EscapeDataString(vid)}");

        using var response = await YouTubeHttpResilience.SendWithRetriesAsync(
            YouTubeSharedHttp.Shared,
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, watchUri);
                request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml");
                return request;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        var host = response.RequestMessage?.RequestUri?.Host ?? "www.youtube.com";
        log?.Invoke($"[Net] GET {host} → HTTP {(int)response.StatusCode} {response.StatusCode}");

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string ExtractApiKey(string html)
    {
        var m = Regex.Match(html, @"""INNERTUBE_API_KEY""\s*:\s*""(?<key>[^""]+)""", RegexOptions.CultureInvariant);
        if (!m.Success)
        {
            throw new InvalidOperationException("Could not find INNERTUBE_API_KEY in YouTube HTML.");
        }

        return m.Groups["key"].Value;
    }
}
