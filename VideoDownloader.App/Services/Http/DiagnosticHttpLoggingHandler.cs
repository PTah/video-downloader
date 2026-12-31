using System.Diagnostics;
using System.Net.Http;
using VideoDownloader.App.Services.Diagnostics;

namespace VideoDownloader.App.Services.Http;

/// <summary>
/// When <see cref="AppDiagnostics.LogHttpTraffic"/> is on, logs each request/response to <see cref="AppSessionLog"/>.
/// </summary>
public sealed class DiagnosticHttpLoggingHandler : DelegatingHandler
{
    public DiagnosticHttpLoggingHandler(HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (!AppDiagnostics.LogHttpTraffic)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var uri = request.RequestUri?.ToString() ?? "?";
        var safeUri = uri.Length > 900 ? uri[..897] + "..." : uri;
        var method = request.Method.Method;
        AppSessionLog.Write("HTTP", $"=> {method} {safeUri}");

        var sw = Stopwatch.StartNew();
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            var media = response.Content.Headers.ContentType?.MediaType;
            var len = response.Content.Headers.ContentLength;
            var detail = $"<= {code} {response.StatusCode} in {sw.ElapsedMilliseconds} ms";
            if (!string.IsNullOrEmpty(media))
            {
                detail += $"; Content-Type: {media}";
            }

            if (len is > 0)
            {
                detail += $"; Content-Length: {len}";
            }

            AppSessionLog.Write("HTTP", detail);
            return response;
        }
        catch (Exception ex)
        {
            AppSessionLog.Write(
                "HTTP",
                $"<= FAILED after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message} | {method} {safeUri}");
            throw;
        }
    }
}
