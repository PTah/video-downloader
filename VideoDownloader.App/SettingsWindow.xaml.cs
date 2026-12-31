using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using VideoDownloader.App.Services.Diagnostics;
using VideoDownloader.App.Services.Settings;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App;

public partial class SettingsWindow : Window
{
    /// <summary>Max wait for the full cookies test (Netscape + HTTP + Innertube). Must match <see cref="TestCookiesButton_Click"/> CTS + WaitAsync.</summary>
    private static readonly TimeSpan CookieTestTimeLimit = TimeSpan.FromMinutes(3);

    public bool RussianUi { get; private set; }
    public bool SkipDownloadWhenOutputFileExists { get; private set; }
    public string? YouTubeCookiesFilePath { get; private set; }
    public bool UseYtDlpForYouTube { get; private set; }
    public string? TemporaryWorkFolder { get; private set; }
    public bool NetworkDiagnosticLog { get; private set; }
    public int YouTubeConnectTimeoutSeconds { get; private set; }
    public int YouTubeRequestTimeoutMinutes { get; private set; }
    public int YouTubeHttpRetryCount { get; private set; }
    public int YouTubeMediaFragmentRetryCount { get; private set; }
    public string? YouTubeHttpProxy { get; private set; }
    public bool YouTubePreferEnvironmentProxy { get; private set; }
    public bool YouTubeGeoBypassEnabled { get; private set; }
    public string? YouTubeGeoBypassCountries { get; private set; }
    public bool BrowserProfileCookieImportEnabled { get; private set; }
    public string BrowserProfileCookieSource { get; private set; } = BrowserProfileCookieSourceValues.Chrome;

    private readonly Action<string>? _journalLog;
    private readonly string? _youtubeCookiesPathAtOpen;
    private readonly bool _browserProfileImportAtOpen;
    private readonly string _browserProfileSourceAtOpen;

    public SettingsWindow(
        bool russianUi,
        bool skipIfFileExists,
        string? youTubeCookiesFilePath,
        bool useYtDlpForYouTube,
        string? temporaryWorkFolder,
        bool networkDiagnosticLog,
        int youtubeConnectTimeoutSeconds,
        int youtubeRequestTimeoutMinutes,
        int youtubeHttpRetryCount,
        int youtubeMediaFragmentRetryCount,
        string? youtubeHttpProxy,
        bool youtubePreferEnvironmentProxy,
        bool youtubeGeoBypassEnabled,
        string? youtubeGeoBypassCountries,
        bool browserProfileCookieImportEnabled,
        string browserProfileCookieSource,
        Action<string>? journalLog = null)
    {
        InitializeComponent();
        _journalLog = journalLog;
        _youtubeCookiesPathAtOpen = youTubeCookiesFilePath;
        _browserProfileImportAtOpen = browserProfileCookieImportEnabled;
        _browserProfileSourceAtOpen = string.IsNullOrWhiteSpace(browserProfileCookieSource)
            ? BrowserProfileCookieSourceValues.Chrome
            : browserProfileCookieSource.Trim();
        RussianUi = russianUi;
        SkipDownloadWhenOutputFileExists = skipIfFileExists;
        YouTubeCookiesFilePath = youTubeCookiesFilePath;
        BrowserProfileCookieImportEnabled = browserProfileCookieImportEnabled;
        BrowserProfileCookieSource = _browserProfileSourceAtOpen;
        UseYtDlpForYouTube = useYtDlpForYouTube;
        TemporaryWorkFolder = temporaryWorkFolder;
        NetworkDiagnosticLog = networkDiagnosticLog;
        YouTubeConnectTimeoutSeconds = Math.Clamp(youtubeConnectTimeoutSeconds, 10, 600);
        YouTubeRequestTimeoutMinutes = Math.Clamp(youtubeRequestTimeoutMinutes, 1, 120);
        YouTubeHttpRetryCount = Math.Clamp(youtubeHttpRetryCount, 1, 30);
        YouTubeMediaFragmentRetryCount = Math.Clamp(youtubeMediaFragmentRetryCount, 1, 30);
        YouTubeHttpProxy = string.IsNullOrWhiteSpace(youtubeHttpProxy) ? null : youtubeHttpProxy.Trim();
        YouTubePreferEnvironmentProxy = youtubePreferEnvironmentProxy;
        YouTubeGeoBypassEnabled = youtubeGeoBypassEnabled;
        YouTubeGeoBypassCountries = string.IsNullOrWhiteSpace(youtubeGeoBypassCountries)
            ? null
            : youtubeGeoBypassCountries.Trim();

        LanguageComboBox.SelectedIndex = russianUi ? 1 : 0;
        SkipIfFileExistsCheckBox.IsChecked = skipIfFileExists;
        CookieFileTextBox.Text = youTubeCookiesFilePath ?? string.Empty;
        UseYtDlpForYouTubeCheckBox.IsChecked = useYtDlpForYouTube;
        TempFolderTextBox.Text = temporaryWorkFolder ?? string.Empty;
        NetworkDiagnosticLogCheckBox.IsChecked = networkDiagnosticLog;

        YtConnectTimeoutTextBox.Text = YouTubeConnectTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        YtRequestTimeoutTextBox.Text = YouTubeRequestTimeoutMinutes.ToString(CultureInfo.InvariantCulture);
        YtHttpRetriesTextBox.Text = YouTubeHttpRetryCount.ToString(CultureInfo.InvariantCulture);
        YtFragmentRetriesTextBox.Text = YouTubeMediaFragmentRetryCount.ToString(CultureInfo.InvariantCulture);
        YtHttpProxyTextBox.Text = YouTubeHttpProxy ?? string.Empty;
        YtPreferEnvProxyCheckBox.IsChecked = YouTubePreferEnvironmentProxy;
        YtGeoBypassCheckBox.IsChecked = YouTubeGeoBypassEnabled;
        YtGeoCountriesTextBox.Text = YouTubeGeoBypassCountries ?? string.Empty;

        BrowserProfileImportCheckBox.IsChecked = browserProfileCookieImportEnabled;
        BrowserProfileSourceCombo.SelectedIndex =
            string.Equals(_browserProfileSourceAtOpen, BrowserProfileCookieSourceValues.Edge, StringComparison.OrdinalIgnoreCase)
                ? 1
                : 0;
        BrowserProfileSourceCombo.IsEnabled = browserProfileCookieImportEnabled;
        BrowserProfileImportCheckBox.Checked += (_, _) =>
        {
            BrowserProfileSourceCombo.IsEnabled = true;
        };
        BrowserProfileImportCheckBox.Unchecked += (_, _) =>
        {
            BrowserProfileSourceCombo.IsEnabled = false;
        };

        ApplyLocalizedStrings(russianUi);

        if (BuildFlags.NativeYouTubeOnly)
        {
            UseYtDlpForYouTube = false;
            UseYtDlpForYouTubeCheckBox.IsChecked = false;
            UseYtDlpForYouTubeCheckBox.Visibility = Visibility.Collapsed;
        }
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyLocalizedStrings(LanguageComboBox.SelectedIndex == 1);
    }

    private void GetCookiesWebViewButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("UI", "Settings: «Sign in (browser)…» clicked (open WebView2).");
        }

        var ru = LanguageComboBox.SelectedIndex == 1;
        var dlg = new YouTubeCookieWebViewWindow(ru) { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ExportedCookiePath))
        {
            CookieFileTextBox.Text = dlg.ExportedCookiePath;
            YouTubeSharedHttp.ApplyCookies(BuildLiveCookieSettings());
            if (AppDiagnostics.LogUiAudit)
            {
                AppSessionLog.Write("UI", $"Settings: WebView export applied, path: {dlg.ExportedCookiePath}");
            }
        }
        else if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("UI", "Settings: WebView cookies dialog closed without a new export.");
        }
    }

    private void BrowseCookiesButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = LanguageComboBox.SelectedIndex == 1
                ? "\u0424\u0430\u0439\u043b cookies YouTube (Netscape)"
                : "YouTube cookies file (Netscape)",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            CookieFileTextBox.Text = dlg.FileName;
        }
    }

    private async void TestCookiesButton_Click(object sender, RoutedEventArgs e)
    {
        var ru = LanguageComboBox.SelectedIndex == 1;
        var logEnabled = NetworkDiagnosticLogCheckBox.IsChecked == true;
        var path = CookieFileTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(path))
        {
            var m = ru ? "\u0423\u043a\u0430\u0436\u0438\u0442\u0435 \u043f\u0443\u0442\u044c \u043a \u0444\u0430\u0439\u043b\u0443 cookies."
                : "Set the cookies file path first.";
            if (logEnabled)
            {
                AppendCookiesJournal($"[Cookies test] {m}");
            }

            MessageBox.Show(
                this,
                m,
                ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!File.Exists(path))
        {
            var m = ru ? "\u0424\u0430\u0439\u043b \u043d\u0435 \u043d\u0430\u0439\u0434\u0435\u043d." : "File not found.";
            if (logEnabled)
            {
                AppendCookiesJournal($"[Cookies test] {m} ({path})");
            }

            MessageBox.Show(
                this,
                m,
                ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        Mouse.OverrideCursor = Cursors.Wait;
        TestCookiesButton.IsEnabled = false;
        AppSessionLog.Write("CookiesTest", $"Starting cookies file test (path: {path})");
        if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("UI", "Settings: «Test cookies file» clicked.");
        }

        try
        {
            var testCookieSettings = BuildLiveCookieSettings(path);
            var restoreCookieSettings = BuildRestoreCookieSettings();
            using var testCts = new CancellationTokenSource(CookieTestTimeLimit);
            var workTask = Task.Run(
                () => PerformCookieTestAsync(path, ru, restoreCookieSettings, testCookieSettings, testCts.Token),
                CancellationToken.None);

            NetscapeCookieFile.NetscapeCookieAnalysisReport report;
            NetscapeCookieFile.YoutubeCookieHttpProbeResult probe;
            bool nativeOk;
            string fullReport;
            try
            {
                var outcome = await workTask.WaitAsync(CookieTestTimeLimit).ConfigureAwait(true);
                report = outcome.Report;
                probe = outcome.Probe;
                nativeOk = outcome.NativeOk;
                fullReport = outcome.FullReport;
            }
            catch (TimeoutException)
            {
                AppSessionLog.Write("CookiesTest", "Stopped: WaitAsync time limit (worker may still be running on thread pool).");
                try
                {
                    testCts.Cancel();
                }
                catch
                {
                    // ignore
                }

                // Stuck HTTP may never return — do not await workTask or the UI would hang forever
                // (WaitAsync already gave up; the same task is still running on the thread pool).
                // Restore the process-wide cookie jar immediately.
                try
                {
                    YouTubeSharedHttp.ApplyCookies(restoreCookieSettings);
                }
                catch
                {
                    // ignore
                }

                var m = ru
                    ? "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 \u043f\u0440\u0435\u0440\u0432\u0430\u043d\u0430: \u0442\u0430\u0439\u043c\u0430\u0443\u0442 ~3 \u043c\u0438\u043d \u0438\u043b\u0438 \u043d\u0435\u0442 \u043e\u0442\u0432\u0435\u0442\u0430 \u0441\u0435\u0442\u0438 \u2014 \u043e\u0431\u043d\u043e\u0432\u0438\u0442\u0435 cookies \u0438 \u043f\u043e\u0432\u0442\u043e\u0440\u0438\u0442\u0435 \u043f\u043e\u0437\u0436\u0435."
                    : "The cookies test timed out (~3 minutes) or the network did not respond in time. You can try again after the network is stable.";
                if (logEnabled)
                {
                    AppendCookiesJournal($"[Cookies test] {m}");
                }

                MessageBox.Show(
                    this,
                    m,
                    ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            catch (OperationCanceledException)
            {
                AppSessionLog.Write("CookiesTest", "Stopped: operation cancelled or token fired.");
                try
                {
                    YouTubeSharedHttp.ApplyCookies(restoreCookieSettings);
                }
                catch
                {
                    // ignore
                }

                var m = ru
                    ? "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 \u043e\u0442\u043c\u0435\u043d\u0435\u043d\u0430 \u0438\u043b\u0438 \u043f\u0440\u0435\u0440\u0432\u0430\u043d\u0430 \u043f\u043e \u0442\u0430\u0439\u043c\u0430\u0443\u0442\u0443 (~3 \u043c\u0438\u043d)."
                    : "The cookies test was cancelled or hit the time limit (~3 minutes).";
                if (logEnabled)
                {
                    AppendCookiesJournal($"[Cookies test] {m}");
                }

                MessageBox.Show(
                    this,
                    m,
                    ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (logEnabled)
            {
                var pathLabel = ru ? "\u041f\u0443\u0442\u044c: " : "Path: ";
                AppendCookiesJournal($"[Cookies test]{Environment.NewLine}{pathLabel}{path}{Environment.NewLine}{fullReport}");
            }

            MessageBoxImage icon;
            if (!probe.ReachedServer || !nativeOk)
            {
                icon = MessageBoxImage.Error;
            }
            else if (report.MalformedTabCountLines == 0
                     && report.YoutubeAcceptedLines > 0
                     && probe.StatusCode is >= 200 and < 400)
            {
                icon = MessageBoxImage.Information;
            }
            else
            {
                icon = MessageBoxImage.Warning;
            }

            string body;
            if (icon == MessageBoxImage.Information)
            {
                body = ru
                    ? "\u0414\u0430, \u043f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 \u043f\u0440\u043e\u0448\u043b\u0430, \u043a\u0443\u043a\u0438\u0441\u044b \u0432\u0430\u043b\u0438\u0434\u043d\u044b\u0435."
                    : "Yes — the check passed; your cookies are valid.";
            }
            else
            {
                body = fullReport;
                if (body.Length > 4000)
                {
                    body = body[..4000] + "...";
                }
            }

            MessageBox.Show(
                this,
                body,
                ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                MessageBoxButton.OK,
                icon);
        }
        catch (Exception ex)
        {
            AppSessionLog.Write("CookiesTest", $"Unhandled error in cookie test UI: {ex.GetType().Name}: {ex.Message}");
            var err = (ru ? "\u041e\u0448\u0438\u0431\u043a\u0430: " : "Error: ") + ex.Message;
            if (NetworkDiagnosticLogCheckBox.IsChecked == true)
            {
                AppendCookiesJournal($"[Cookies test] {err}");
            }

            MessageBox.Show(
                this,
                err,
                ru ? "\u0422\u0435\u0441\u0442 cookies" : "Cookies test",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            TestCookiesButton.IsEnabled = true;
            AppSessionLog.Write("CookiesTest", "Cookie test handler finished (UI reset).");
        }
    }

    private sealed record CookieTestOutcome(
        NetscapeCookieFile.NetscapeCookieAnalysisReport Report,
        NetscapeCookieFile.YoutubeCookieHttpProbeResult Probe,
        bool NativeOk,
        string FullReport);

    private UserSettings BuildLiveCookieSettings() =>
        BuildLiveCookieSettings(CookieFileTextBox.Text.Trim());

    private UserSettings BuildLiveCookieSettings(string netscapePath) =>
        new()
        {
            YouTubeCookiesFilePath = string.IsNullOrWhiteSpace(netscapePath) ? null : netscapePath,
            BrowserProfileCookieImportEnabled = BrowserProfileImportCheckBox.IsChecked == true,
            BrowserProfileCookieSource = BrowserProfileSourceCombo.SelectedIndex == 0
                ? BrowserProfileCookieSourceValues.Chrome
                : BrowserProfileCookieSourceValues.Edge
        };

    private UserSettings BuildRestoreCookieSettings() =>
        new()
        {
            YouTubeCookiesFilePath = _youtubeCookiesPathAtOpen,
            BrowserProfileCookieImportEnabled = _browserProfileImportAtOpen,
            BrowserProfileCookieSource = _browserProfileSourceAtOpen
        };

    private static async Task<CookieTestOutcome> PerformCookieTestAsync(
        string path,
        bool ru,
        UserSettings restoreCookieSettings,
        UserSettings testCookieSettings,
        CancellationToken cancellationToken)
    {
        if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("CookiesTest", "Phase: analyze Netscape cookie file (local)");
        }

        var report = NetscapeCookieFile.AnalyzeFile(path);
        cancellationToken.ThrowIfCancellationRequested();

        if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("CookiesTest", "Phase: GET https://www.youtube.com/ with jar from file");
        }

        var probe = await NetscapeCookieFile.ProbeYoutubeHomeAsync(path, cancellationToken).ConfigureAwait(false);

        var sb = new StringBuilder();
        if (ru)
        {
            sb.AppendLine("\u2014 \u0424\u043e\u0440\u043c\u0430\u0442 Netscape / \u043e\u0442\u0431\u043e\u0440 \u0434\u043b\u044f YouTube \u2014");
            sb.AppendLine(
                $"\u0420\u0430\u0437\u043c\u0435\u0440: {report.FileSizeBytes} \u0431\u0430\u0439\u0442, \u0441\u0442\u0440\u043e\u043a: {report.TotalLines}");
            sb.AppendLine($"\u041f\u0443\u0441\u0442\u044b\u0435 / \u043a\u043e\u043c\u043c\u0435\u043d\u0442\u0430\u0440\u0438\u0438: {report.CommentOrEmptySkipped}");
            sb.AppendLine(
                $"\u041d\u0435\u043a\u043e\u0440\u0440\u0435\u043a\u0442\u043d\u044b\u0445 \u0441\u0442\u0440\u043e\u043a (\u043d\u0435 7+ \u043f\u043e\u043b\u0435\u0439 \u0447\u0435\u0440\u0435\u0437 Tab): {report.MalformedTabCountLines}");
            sb.AppendLine($"\u041f\u0440\u043e\u0441\u0440\u043e\u0447\u0435\u043d\u043d\u044b\u0445 cookie: {report.ExpiredLines}");
            sb.AppendLine(
                $"\u0421\u0442\u0440\u043e\u043a \u043d\u0435 \u0434\u043b\u044f YouTube/Google (\u0434\u043e\u043c\u0435\u043d): {report.NonYoutubeDomainLines}");
            sb.AppendLine(
                $"\u041f\u0440\u0438\u043d\u044f\u0442\u043e cookie \u0434\u043b\u044f YouTube: {report.YoutubeAcceptedLines}");
        }
        else
        {
            sb.AppendLine("\u2014 Netscape file / YouTube-related rows \u2014");
            sb.AppendLine($"Size: {report.FileSizeBytes} bytes, lines: {report.TotalLines}");
            sb.AppendLine($"Blank / comments: {report.CommentOrEmptySkipped}");
            sb.AppendLine($"Malformed rows (not 7+ tab-separated fields): {report.MalformedTabCountLines}");
            sb.AppendLine($"Expired cookies: {report.ExpiredLines}");
            sb.AppendLine($"Rows not for YouTube/Google domains: {report.NonYoutubeDomainLines}");
            sb.AppendLine($"YouTube-accepted cookie rows: {report.YoutubeAcceptedLines}");
        }

        if (report.CookieNamesSample.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(
                ru
                    ? "\u0418\u043c\u0435\u043d\u0430 cookie (\u043f\u0440\u0438\u043c\u0435\u0440):"
                    : "Cookie names (sample):");
            sb.AppendLine(string.Join(", ", report.CookieNamesSample));
        }

        if (report.DomainsSample.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(ru ? "\u0414\u043e\u043c\u0435\u043d\u044b (\u043f\u0440\u0438\u043c\u0435\u0440):" : "Domains (sample):");
            sb.AppendLine(string.Join(", ", report.DomainsSample));
        }

        sb.AppendLine();
        sb.AppendLine(ru ? "\u2014 HTTP GET https://www.youtube.com/ \u2014" : "\u2014 HTTP GET https://www.youtube.com/ \u2014");
        if (probe.ReachedServer && probe.StatusCode is { } code)
        {
            sb.AppendLine(
                ru
                    ? $"\u041e\u0442\u0432\u0435\u0442 \u0441\u0435\u0440\u0432\u0435\u0440\u0430: HTTP {code}"
                    : $"Server response: HTTP {code}");
        }
        else
        {
            sb.AppendLine(
                (ru ? "\u0417\u0430\u043f\u0440\u043e\u0441 \u043d\u0435 \u0443\u0434\u0430\u043b\u0441\u044f: " : "Request failed: ")
                + (probe.ErrorMessage ?? "?"));
        }

        sb.AppendLine();
        sb.AppendLine(
            ru
                ? "\u041f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 HTTP \u043d\u0435 \u043f\u043e\u0434\u0442\u0432\u0435\u0440\u0436\u0434\u0430\u0435\u0442 \u0432\u0445\u043e\u0434 \u0432 \u0430\u043a\u043a\u0430\u0443\u043d\u0442; \u0444\u0430\u0439\u043b \u0434\u043e\u043b\u0436\u0435\u043d \u0447\u0438\u0442\u0430\u0442\u044c\u0441\u044f \u043a\u0430\u043a Netscape, \u0437\u0430\u043f\u0440\u043e\u0441 \u2014 \u0447\u0442\u043e \u0445\u043e\u0441\u0442 \u0434\u043e\u0441\u0442\u0443\u043f\u0435\u043d."
                : "HTTP check does not prove sign-in; it confirms Netscape parsing and that www.youtube.com responds.");

        sb.AppendLine();
        sb.AppendLine(
            ru
                ? "\u2014 \u041d\u0430\u0442\u0438\u0432\u043d\u0430\u044f \u043f\u0440\u043e\u0432\u0435\u0440\u043a\u0430 (\u0442\u043e\u0442 \u0436\u0435 Innertube, \u0447\u0442\u043e \u043f\u0440\u0438 \u0441\u043a\u0430\u0447\u0438\u0432\u0430\u043d\u0438\u0438) \u2014"
                : "\u2014 Native probe (same Innertube path as download) \u2014");
        sb.AppendLine(
            ru
                ? $"\u0422\u0435\u0441\u0442\u043e\u0432\u043e\u0435 \u0432\u0438\u0434\u0435\u043e (id): {YouTubeNativeCookieProbe.TestVideoId}"
                : $"Test video id: {YouTubeNativeCookieProbe.TestVideoId}");

        var nativeOk = false;
        try
        {
            if (AppDiagnostics.LogUiAudit)
            {
                AppSessionLog.Write("CookiesTest", "Phase: Innertube player/metadata (shared HttpClient + test cookies)");
            }

            YouTubeSharedHttp.ApplyCookies(testCookieSettings);
            try
            {
                // Parent <see cref="CookieTestTimeLimit"/> on the outer CTS already cancels this chain.
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var player = new YouTubePlayerClient();
                var meta = await player
                    .GetMetadataAsync(
                        YouTubeNativeCookieProbe.TestVideoId,
                        linked.Token,
                        line => sb.AppendLine(line))
                    .ConfigureAwait(false);
                nativeOk = true;
                sb.AppendLine();
                sb.AppendLine(
                    ru
                        ? $"\u0420\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442: OK \u2014 \u043f\u043e\u0442\u043e\u043a\u0438 \u043f\u043e\u043b\u0443\u0447\u0435\u043d\u044b (\u043a\u0430\u043a \u043f\u0435\u0440\u0435\u0434 \u0441\u043a\u0430\u0447\u0438\u0432\u0430\u043d\u0438\u0435\u043c)."
                        : "Result: OK — streams resolved (same step as before download).");
                sb.AppendLine(
                    ru
                        ? $"\u0417\u0430\u0433\u043e\u043b\u043e\u0432\u043e\u043a: {meta.Title}"
                        : $"Title: {meta.Title}");
                sb.AppendLine(
                    ru
                        ? $"\u0412\u0430\u0440\u0438\u0430\u043d\u0442\u043e\u0432 \u043f\u043e\u0442\u043e\u043a\u0430: {meta.Variants.Count}"
                        : $"Stream variants: {meta.Variants.Count}");
                sb.AppendLine(
                    ru
                        ? "\u041a\u043e\u043d\u043a\u0440\u0435\u0442\u043d\u044b\u0439 \u0440\u043e\u043b\u0438\u043a \u043c\u043e\u0436\u0435\u0442 \u0442\u0440\u0435\u0431\u043e\u0432\u0430\u0442\u044c \u0434\u0440\u0443\u0433\u0438\u0445 \u043f\u0440\u0430\u0432 / \u0432\u043e\u0437\u0440\u0430\u0441\u0442\u043d\u044b\u0439 \u043a\u043e\u043d\u0442\u0435\u043d\u0442."
                        : "Another video may still be age-gated, region-blocked, or need fresher cookies.");
            }
            finally
            {
                YouTubeSharedHttp.ApplyCookies(restoreCookieSettings);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sb.AppendLine();
            sb.AppendLine(
                ru
                    ? "\u0420\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442: \u043e\u0448\u0438\u0431\u043a\u0430 \u2014 \u0442\u0430\u043a\u043e\u0439 \u0436\u0435 \u043f\u0443\u0442\u044c \u043d\u0435 \u043f\u0440\u043e\u0439\u0434\u0451\u0442 \u043f\u0440\u0438 \u0441\u043a\u0430\u0447\u0438\u0432\u0430\u043d\u0438\u0438."
                    : "Result: failed — downloads would hit the same Innertube error.");
            sb.AppendLine(ex.Message);
            try
            {
                YouTubeSharedHttp.ApplyCookies(restoreCookieSettings);
            }
            catch
            {
                // ignore restore errors
            }
        }

        var probeSummary = probe.ReachedServer && probe.StatusCode is { } sc
            ? $"HTTP {sc}"
            : (probe.ErrorMessage ?? "no HTTP response");
        AppSessionLog.Write(
            "CookiesTest",
            $"Worker finished: nativeOk={nativeOk}; youtube.com probe: {probeSummary}; yt cookie rows: {report.YoutubeAcceptedLines}");

        return new CookieTestOutcome(report, probe, nativeOk, sb.ToString());
    }

    private void BrowseTempFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = LanguageComboBox.SelectedIndex == 1
                ? "\u0412\u0440\u0435\u043c\u0435\u043d\u043d\u0430\u044f \u043f\u0430\u043f\u043a\u0430 \u0434\u043b\u044f \u0437\u0430\u0433\u0440\u0443\u0437\u043a\u0438 \u0438 \u043e\u0431\u0440\u0430\u0431\u043e\u0442\u043a\u0438"
                : "Temporary work folder for download/conversion"
        };

        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            TempFolderTextBox.Text = dlg.FolderName;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        RussianUi = LanguageComboBox.SelectedIndex == 1;
        SkipDownloadWhenOutputFileExists = SkipIfFileExistsCheckBox.IsChecked != false;
        var cookiesPath = CookieFileTextBox.Text.Trim();
        YouTubeCookiesFilePath = string.IsNullOrWhiteSpace(cookiesPath) ? null : cookiesPath;

        var tempPath = TempFolderTextBox.Text.Trim();
        TemporaryWorkFolder = string.IsNullOrWhiteSpace(tempPath) ? null : tempPath;

        UseYtDlpForYouTube = BuildFlags.NativeYouTubeOnly
            ? false
            : UseYtDlpForYouTubeCheckBox.IsChecked != false;
        NetworkDiagnosticLog = NetworkDiagnosticLogCheckBox.IsChecked == true;

        YouTubeConnectTimeoutSeconds = ParseBoundedInt(
            YtConnectTimeoutTextBox.Text,
            YouTubeConnectTimeoutSeconds,
            10,
            600);
        YouTubeRequestTimeoutMinutes = ParseBoundedInt(
            YtRequestTimeoutTextBox.Text,
            YouTubeRequestTimeoutMinutes,
            1,
            120);
        YouTubeHttpRetryCount = ParseBoundedInt(
            YtHttpRetriesTextBox.Text,
            YouTubeHttpRetryCount,
            1,
            30);
        YouTubeMediaFragmentRetryCount = ParseBoundedInt(
            YtFragmentRetriesTextBox.Text,
            YouTubeMediaFragmentRetryCount,
            1,
            30);

        var px = YtHttpProxyTextBox.Text.Trim();
        YouTubeHttpProxy = string.IsNullOrEmpty(px) ? null : px;
        YouTubePreferEnvironmentProxy = YtPreferEnvProxyCheckBox.IsChecked != false;
        YouTubeGeoBypassEnabled = YtGeoBypassCheckBox.IsChecked != false;
        var gc = YtGeoCountriesTextBox.Text.Trim();
        YouTubeGeoBypassCountries = string.IsNullOrEmpty(gc) ? null : gc;

        BrowserProfileCookieImportEnabled = BrowserProfileImportCheckBox.IsChecked == true;
        BrowserProfileCookieSource = BrowserProfileSourceCombo.SelectedIndex == 0
            ? BrowserProfileCookieSourceValues.Chrome
            : BrowserProfileCookieSourceValues.Edge;

        DialogResult = true;
        Close();
    }

    private static int ParseBoundedInt(string text, int previous, int min, int max)
    {
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
        {
            return Math.Clamp(v, min, max);
        }

        return Math.Clamp(previous, min, max);
    }

    private void ApplyLocalizedStrings(bool ru)
    {
        Title = ru ? "\u041d\u0430\u0441\u0442\u0440\u043e\u0439\u043a\u0438" : "Settings";
        LanguageLabel.Text = ru ? "\u042f\u0437\u044b\u043a \u0438\u043d\u0442\u0435\u0440\u0444\u0435\u0439\u0441\u0430" : "Language";
        SkipIfFileExistsText.Text = ru
            ? "\u041d\u0435 \u0441\u043a\u0430\u0447\u0438\u0432\u0430\u0442\u044c, \u0435\u0441\u043b\u0438 \u0446\u0435\u043b\u0435\u0432\u043e\u0439 .mp4 \u0443\u0436\u0435 \u0441\u0443\u0449\u0435\u0441\u0442\u0432\u0443\u0435\u0442 (\u0434\u0430\u0436\u0435 \u0435\u0441\u043b\u0438 ID \u0435\u0449\u0435 \u043d\u0435 \u0432 \u0430\u0440\u0445\u0438\u0432\u0435)"
            : "Skip download when the target .mp4 already exists (even if the video ID is not in the archive yet)";
        NetworkDiagnosticLogText.Text = ru
            ? "\u0420\u0430\u0441\u0448\u0438\u0440\u0435\u043d\u043d\u043e\u0435 \u043b\u043e\u0433\u0438\u0440\u043e\u0432\u0430\u043d\u0438\u0435 \u0432 dl_app.log: \u0437\u0430\u043f\u0443\u0441\u043a/\u0432\u044b\u0445\u043e\u0434, HTTP-\u0437\u0430\u043f\u0440\u043e\u0441\u044b \u0438 \u043e\u0442\u0432\u0435\u0442\u044b (YouTube, RuTube, HLS, \u043f\u0440\u043e\u0431\u0430 cookies), \u0434\u0435\u0439\u0441\u0442\u0432\u0438\u044f \u0432 \u043e\u043a\u043d\u0435 cookies (\u043a\u043d\u043e\u043f\u043a\u0438, \u044d\u0442\u0430\u043f\u044b \u0442\u0435\u0441\u0442\u0430). \u041f\u043e\u043b\u043d\u044b\u0439 \u043e\u0442\u0447\u0451\u0442 \u0442\u0435\u0441\u0442\u0430 cookies \u0434\u0443\u0431\u043b\u0438\u0440\u0443\u0435\u0442\u0441\u044f \u0432 \u0436\u0443\u0440\u043d\u0430\u043b \u043f\u0440\u0438 \u044d\u0442\u043e\u0439 \u0433\u0430\u043b\u043e\u0447\u043a\u0435."
            : "Extended logging to dl_app.log: app start/exit, HTTP requests and responses (YouTube, RuTube, HLS, cookie probe), cookie UI (buttons, test phases). Full cookie test report also mirrors to the journal when this box is checked.";
        CookieFileLabel.Text = ru
            ? "\u0424\u0430\u0439\u043b cookies YouTube (\u043d\u0435\u043e\u0431\u044f\u0437\u0430\u0442\u0435\u043b\u044c\u043d\u043e, \u0444\u043e\u0440\u043c\u0430\u0442 Netscape)"
            : "YouTube cookies file (optional, Netscape format)";
        CookiesOptionalHintText.Text = ru
            ? "\u041a\u043d\u043e\u043f\u043a\u0430 «\u0412\u0445\u043e\u0434 \u0432 YouTube…» \u043e\u0442\u043a\u0440\u044b\u0432\u0430\u0435\u0442 \u043e\u043a\u043d\u043e \u0432\u0445\u043e\u0434\u0430 \u0438 \u0441\u043e\u0445\u0440\u0430\u043d\u044f\u0435\u0442 cookies \u0430\u0432\u0442\u043e\u043c\u0430\u0442\u0438\u0447\u0435\u0441\u043a\u0438. \u0414\u043b\u044f \u043f\u0443\u0431\u043b\u0438\u0447\u043d\u044b\u0445 \u0440\u043e\u043b\u0438\u043a\u043e\u0432 cookies \u043d\u0435 \u043d\u0443\u0436\u043d\u044b."
            : "Use «Sign in (browser)…» to log in via the built-in window and save cookies automatically. Cookies are not needed for simple public videos.";
        TempFolderLabel.Text = ru
            ? "\u0412\u0440\u0435\u043c\u0435\u043d\u043d\u0430\u044f \u043f\u0430\u043f\u043a\u0430 (\u043d\u0435\u043e\u0431\u044f\u0437\u0430\u0442\u0435\u043b\u044c\u043d\u043e)"
            : "Temporary work folder (optional)";
        GetCookiesWebViewButton.Content = ru
            ? "\u0412\u0445\u043e\u0434 \u0432 YouTube…"
            : "Sign in (browser)…";
        BrowseCookiesButton.Content = ru ? "\u041e\u0431\u0437\u043e\u0440..." : "Browse...";
        TestCookiesButton.Content = ru
            ? "\u041f\u0440\u043e\u0432\u0435\u0440\u0438\u0442\u044c \u0444\u0430\u0439\u043b cookies"
            : "Test cookies file";
        BrowseTempFolderButton.Content = ru ? "\u041e\u0431\u0437\u043e\u0440..." : "Browse...";
        UseYtDlpForYouTubeText.Text = ru
            ? "\u0420\u0435\u0436\u0438\u043c yt-dlp \u043e\u0442\u043a\u043b\u044e\u0447\u0451\u043d \u0432 \u044d\u0442\u043e\u0439 \u0441\u0431\u043e\u0440\u043a\u0435."
            : "yt-dlp mode is disabled in this build.";
        PortableToolsHintText.Text = ru
            ? "\u041d\u0430\u0442\u0438\u0432\u043d\u044b\u0439 YouTube: \u0434\u043e\u0441\u0442\u0430\u0442\u043e\u0447\u043d\u043e ffmpeg \u0432 PATH \u0438\u043b\u0438 .\\tools\\ffmpeg.exe."
            : "Native YouTube needs ffmpeg on PATH or .\\tools\\ffmpeg.exe.";
        YouTubeHttpGroupBox.Header = ru ? "YouTube (\u043d\u0430\u0442\u0438\u0432): HTTP" : "YouTube (native) HTTP";
        YtConnectTimeoutLabel.Text = ru
            ? "\u0422\u0430\u0439\u043c\u0430\u0443\u0442 \u043f\u043e\u0434\u043a\u043b\u044e\u0447\u0435\u043d\u0438\u044f (TCP+TLS, \u0441\u0435\u043a)"
            : "Connect timeout (TCP+TLS, seconds)";
        YtRequestTimeoutLabel.Text = ru
            ? "\u0422\u0430\u0439\u043c\u0430\u0443\u0442 \u0437\u0430\u043f\u0440\u043e\u0441\u0430 (\u043e\u043f\u0435\u0440\u0430\u0446\u0438\u044f \u0446\u0435\u043b\u0438\u043a\u043e\u043c, \u043c\u0438\u043d)"
            : "Request timeout (whole operation, minutes)";
        YtHttpRetriesLabel.Text = ru
            ? "HTTP-\u043f\u043e\u0432\u0442\u043e\u0440\u044b (Innertube / \u0441\u0442\u0440\u0430\u043d\u0438\u0446\u0430)"
            : "HTTP retries (Innertube / page)";
        YtFragmentRetriesLabel.Text = ru
            ? "\u041f\u043e\u0432\u0442\u043e\u0440\u044b \u0447\u0430\u043d\u043a\u043e\u0432 \u043c\u0435\u0434\u0438\u0430 (googlevideo)"
            : "Media chunk retries (googlevideo ranges)";
        YtProxyLabel.Text = ru
            ? "HTTP-\u043f\u0440\u043e\u043a\u0441\u0438 (\u043d\u0435\u043e\u0431\u044f\u0437\u0430\u0442\u0435\u043b\u044c\u043d\u043e, \u043a\u0430\u043a yt-dlp --proxy)"
            : "HTTP proxy (optional, like yt-dlp --proxy)";
        YtPreferEnvProxyText.Text = ru
            ? "\u0415\u0441\u043b\u0438 \u043f\u0440\u043e\u043a\u0441\u0438 \u0432\u044b\u0448\u0435 \u043f\u0443\u0441\u0442\u043e\u0439 \u2014 \u0438\u0441\u043f\u043e\u043b\u044c\u0437\u043e\u0432\u0430\u0442\u044c \u043f\u0435\u0440\u0435\u043c\u0435\u043d\u043d\u044b\u0435 HTTPS_PROXY / HTTP_PROXY"
            : "When proxy field is empty, also use HTTPS_PROXY / HTTP_PROXY environment variables";
        YtGeoBypassText.Text = ru
            ? "\u041e\u0431\u0445\u043e\u0434 \u0433\u0435\u043e: \u043d\u0435\u0441\u043a\u043e\u043b\u044c\u043a\u043e \u0440\u0435\u0433\u0438\u043e\u043d\u043e\u0432 Innertube (gl), \u043f\u043e \u0441\u043c\u044b\u0441\u043b\u0443 \u043a\u0430\u043a yt-dlp geo-bypass"
            : "Geo bypass: multiple Innertube regions (gl), yt-dlp-style";
        YtGeoCountriesLabel.Text = ru
            ? "\u041a\u043e\u0434\u044b \u0440\u0435\u0433\u0438\u043e\u043d\u043e\u0432 \u0434\u043b\u044f geo (\u0447\u0435\u0440\u0435\u0437 \u0437\u0430\u043f\u044f\u0442\u0443\u044e, ISO, \u043f\u0443\u0441\u0442\u043e \u0432\u0441\u0442\u0440\u043e\u0435\u043d\u043d\u044b\u0439 \u0441\u043f\u0438\u0441\u043e\u043a)"
            : "Geo region codes (comma-separated ISO; empty = built-in default list)";
        YouTubeHttpHintText.Text = ru
            ? "\u0422\u0430\u0439\u043c\u0430\u0443\u0442\u044b/\u043f\u0440\u043e\u043a\u0441\u0438/\u0433\u0435\u043e \u2014 \u0434\u043e\u043f\u043e\u043b\u043d\u0438\u0442\u0435\u043b\u044c\u043d\u044b\u0435 \u0441\u043f\u043e\u0441\u043e\u0431\u044b \u043e\u0431\u0445\u043e\u0434\u0430 \u043f\u0440\u0438 \u0431\u043b\u043e\u043a\u0438\u0440\u043e\u0432\u043a\u0430\u0445 (\u0443 .NET \u0434\u0440\u0443\u0433\u043e\u0439 TLS, \u0447\u0435\u043c \u0443 yt-dlp). SOCKS \u0432 \u043f\u043e\u043b\u0435 \u043f\u0440\u043e\u043a\u0441\u0438 \u043d\u0435 \u043f\u043e\u0434\u0434\u0435\u0440\u0436\u0438\u0432\u0430\u0435\u0442\u0441\u044f."
            : "Timeouts, proxy, and geo regions help when networks block YouTube (.NET uses a different TLS stack than yt-dlp). SOCKS is not supported in the proxy field-use an HTTP proxy port.";
        BrowserProfileImportText.Text = ru
            ? "\u0422\u0430\u043a\u0436\u0435 \u043f\u043e\u0434\u0442\u044f\u043d\u0443\u0442\u044c cookies \u0438\u0437 \u043b\u043e\u043a\u0430\u043b\u044c\u043d\u043e\u0433\u043e \u043f\u0440\u043e\u0444\u0438\u043b\u044f Chrome \u0438\u043b\u0438 Edge (\u0442\u043e\u043b\u044c\u043a\u043e Default; Windows). \u0417\u0430\u043a\u0440\u043e\u0439\u0442\u0435 \u0431\u0440\u0430\u0443\u0437\u0435\u0440, \u0435\u0441\u043b\u0438 \u0444\u0430\u0439\u043b \u0437\u0430\u0431\u043b\u043e\u043a\u0438\u0440\u043e\u0432\u0430\u043d."
            : "Also merge cookies from the local Chrome or Edge profile (Default only; Windows). Close the browser if the cookie database is locked.";
        BrowserProfileSourceLabel.Text = ru ? "\u0411\u0440\u0430\u0443\u0437\u0435\u0440:" : "Browser:";
        OkButton.Content = "OK";
        CancelButton.Content = ru ? "\u041e\u0442\u043c\u0435\u043d\u0430" : "Cancel";
    }

    private void AppendCookiesJournal(string message)
    {
        _journalLog?.Invoke(message);
    }
}
