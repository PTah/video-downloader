namespace VideoDownloader.App.Services.Diagnostics;

/// <summary>
/// Runtime switches for verbose HTTP / UI audit (mirrors Settings → extended logging).
/// </summary>
public static class AppDiagnostics
{
    /// <summary>Log HTTP requests/responses to dl_app.log (same as Network diagnostic in UI).</summary>
    public static bool LogHttpTraffic { get; private set; }

    /// <summary>Log button clicks and cookie-test phases to dl_app.log.</summary>
    public static bool LogUiAudit { get; private set; }

    public static void Configure(bool networkDiagnosticLog)
    {
        LogHttpTraffic = networkDiagnosticLog;
        LogUiAudit = networkDiagnosticLog;
    }
}
