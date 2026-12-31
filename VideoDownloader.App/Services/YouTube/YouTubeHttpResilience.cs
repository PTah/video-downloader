using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// HTTP/1.1 + limited retries for YouTube: many "remote host closed connection" / SSL surface errors
/// are transient and succeed on retry or with HTTP/1.1 instead of HTTP/2.
/// </summary>
internal sealed class ForceHttp11Handler : DelegatingHandler
{
    public ForceHttp11Handler(HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
        return base.SendAsync(request, cancellationToken);
    }
}

internal static class YouTubeHttpResilience
{
    public static async Task<HttpResponseMessage> SendWithRetriesAsync(
        HttpClient client,
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken,
        int? maxAttemptsOverride = null)
    {
        var maxAttempts = maxAttemptsOverride ?? YouTubeHttpRuntimeConfig.HttpRetryCount;
        Exception? last = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            using var request = requestFactory();
            try
            {
                return await client.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ShouldRetryTransportFailure(ex, cancellationToken) && attempt < maxAttempts - 1)
            {
                last = ex;
                await DelayBeforeRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        throw last ?? new IOException("YouTube HTTP: request failed after retries.");
    }

    private static Task DelayBeforeRetryAsync(int attemptZeroBased, CancellationToken cancellationToken)
    {
        var ms = 250 * (1 << attemptZeroBased);
        return Task.Delay(TimeSpan.FromMilliseconds(Math.Min(ms, 8000)), cancellationToken);
    }

    private static bool ShouldRetryTransportFailure(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (ex is OperationCanceledException)
        {
            return false;
        }

        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case IOException:
                    return true;
                case SocketException:
                    return true;
                case HttpRequestException:
                    return true;
            }
        }

        return false;
    }
}
