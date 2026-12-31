using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using VideoDownloader.App.Services.Diagnostics;
using VideoDownloader.App.Services.Settings;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App;

public partial class YouTubeCookieWebViewWindow : Window
{
    private readonly bool _russianUi;
    private readonly bool _autoSaveToAppData;
    private bool _coreReady;
    private bool _initStarted;

    public string? ExportedCookiePath { get; private set; }

    public YouTubeCookieWebViewWindow(bool russianUi, bool autoSaveToAppData = false)
    {
        _russianUi = russianUi;
        _autoSaveToAppData = autoSaveToAppData;
        InitializeComponent();
        ApplyLocalizedStrings();
    }

    private void ApplyLocalizedStrings()
    {
        Title = T("YouTube — sign in", "YouTube — вход");
        InstructionText.Text = _autoSaveToAppData
            ? T(
                "This video needs a YouTube login. Sign in below, then click «Save cookies». Yurudo will store the cookies itself. The Chrome extension is not required.",
                "Для этого ролика нужен вход в YouTube. Войдите ниже и нажмите «Сохранить cookies». Юрудо сама сохранит вход. Расширение Chrome не требуется.")
            : T(
                "Sign in to YouTube in the window below if required. When your account works, click «Save cookies» — you will be asked where to save the Netscape cookies file (the save dialog starts in the app folder by default).",
                "При необходимости войдите в YouTube в окне ниже. Когда сайт открывается как обычно, нажмите «Сохранить cookies» — откроется запрос, куда сохранить файл Netscape (по умолчанию предлагается папка с приложением).");
        SaveCookiesButton.Content = _autoSaveToAppData
            ? T("Save cookies", "Сохранить cookies")
            : T("Save cookies", "Сохранить cookies");
        CloseButton.Content = T("Close", "Закрыть");
        StatusText.Text = T("Initializing browser…", "Запуск встроенного браузера…");
    }

    private string T(string en, string ru) =>
        _russianUi ? ru : en;

    private async void YouTubeCookieWebViewWindow_ContentRendered(object? sender, EventArgs e)
    {
        if (_initStarted)
        {
            return;
        }

        _initStarted = true;
        // WebView2 в WPF до первой отрисовки часто имеет нулевой rect — пустой белый фон. Инициализируем после layout.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded).Task.ConfigureAwait(true);
        Browser.UpdateLayout();
        if (Browser.ActualWidth < 2 || Browser.ActualHeight < 2)
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render).Task.ConfigureAwait(true);
        }

        await InitializeWebViewAsync().ConfigureAwait(true);
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var profileDir = Path.Combine(
                UserSettingsStore.GetAppDataDirectory(),
                "WebView2Data");
            Directory.CreateDirectory(profileDir);

            var env = await CoreWebView2Environment.CreateAsync(null, profileDir).ConfigureAwait(true);
            await Browser.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            _coreReady = true;

            Browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;

            Browser.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
            Browser.CoreWebView2.ProcessFailed += (_, args) =>
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = T($"Browser process failed: {args.Reason}", $"Сбой процесса браузера: {args.Reason}");
                });
            };

            // Явная навигация надёжнее, чем Source, после EnsureCoreWebView2Async.
            Browser.CoreWebView2.Navigate("https://www.youtube.com/");
            StatusText.Text = T("Open youtube.com — sign in if needed, then save cookies.", "Откройте youtube.com — при необходимости войдите, затем сохраните cookies.");
        }
        catch (Exception ex)
        {
            _coreReady = false;
            StatusText.Text = T(
                "Could not start embedded browser. Install «Microsoft Edge WebView2 Runtime» (Evergreen), then try again.\n" + ex.Message,
                "Не удалось запустить встроенный браузер. Установите среду «Microsoft Edge WebView2 Runtime» (Evergreen) и повторите попытку.\n" + ex.Message);
            MessageBox.Show(
                this,
                T(
                    "Microsoft Edge WebView2 Runtime is required for in-app login.\nhttps://developer.microsoft.com/ru-ru/microsoft-edge/webview2/?form=MA13LH",
                    "Для входа через встроенный браузер нужна среда Microsoft Edge WebView2 Runtime.\nhttps://developer.microsoft.com/ru-ru/microsoft-edge/webview2/?form=MA13LH"),
                T("WebView2", "WebView2"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        Dispatcher.Invoke(() =>
        {
            if (args.IsSuccess)
            {
                StatusText.Text = T("Page loaded.", "Страница загружена.");
            }
            else
            {
                var code = args.HttpStatusCode;
                StatusText.Text = T(
                    $"Load failed (web error: {args.WebErrorStatus}, HTTP: {code}).",
                    $"Ошибка загрузки (web: {args.WebErrorStatus}, HTTP: {code}).");
            }
        });
    }

    private async void SaveCookiesButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_coreReady || Browser.CoreWebView2 is null)
        {
            MessageBox.Show(
                this,
                T("Browser is not ready yet.", "Браузер ещё не готов."),
                T("Cookies", "Cookies"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        SaveCookiesButton.IsEnabled = false;
        try
        {
            if (AppDiagnostics.LogUiAudit)
            {
                AppSessionLog.Write("UI", "WebView: «Save cookies» clicked — collecting from profile.");
            }

            var cookies = await WebViewCookieNetscapeExporter.CollectAllAsync(Browser.CoreWebView2.CookieManager)
                .ConfigureAwait(true);

            if (cookies.Count == 0)
            {
                MessageBox.Show(
                    this,
                    T("No cookies were returned. Open youtube.com and try again.", "Cookies не получены. Откройте youtube.com и повторите."),
                    T("Cookies", "Cookies"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string dest;
            if (_autoSaveToAppData)
            {
                dest = YouTubeCookieAcquisition.DefaultCookiePath;
            }
            else
            {
                var defaultDir = Path.GetFullPath(AppContext.BaseDirectory);
                if (!Directory.Exists(defaultDir))
                {
                    defaultDir = Environment.CurrentDirectory;
                }

                var saveDlg = new SaveFileDialog
                {
                    Title = T("Save cookies file", "Сохранить файл cookies"),
                    FileName = "youtube_cookies_webview.txt",
                    InitialDirectory = defaultDir,
                    Filter = T(
                        "Netscape cookies (*.txt)|*.txt|All files (*.*)|*.*",
                        "Файл cookies Netscape (*.txt)|*.txt|Все файлы (*.*)|*.*"),
                    DefaultExt = "txt",
                    AddExtension = true,
                    OverwritePrompt = true
                };

                if (saveDlg.ShowDialog(this) != true)
                {
                    return;
                }

                dest = saveDlg.FileName;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            WebViewCookieNetscapeExporter.WriteFile(dest, cookies);
            if (_autoSaveToAppData && !NetscapeCookieFile.FileHasLoginCookies(dest))
            {
                MessageBox.Show(
                    this,
                    T("YouTube login cookies were not found. Sign in and try again.",
                        "Cookies входа в YouTube не найдены. Войдите в аккаунт и повторите."),
                    T("Cookies", "Cookies"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            YouTubeCookieAcquisition.PersistCookiePath(dest);
            ExportedCookiePath = dest;

            AppSessionLog.Write("CookiesTest", $"WebView export saved Netscape file: {dest}");

            StatusText.Text = T($"Saved: {dest}", $"Сохранено: {dest}");
            if (!_autoSaveToAppData)
            {
                MessageBox.Show(
                    this,
                    T($"Cookies saved:\n{dest}", $"Cookies сохранены:\n{dest}"),
                    T("Cookies", "Cookies"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                T("Failed to export cookies: ", "Не удалось сохранить cookies: ") + ex.Message,
                T("Cookies", "Cookies"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SaveCookiesButton.IsEnabled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
