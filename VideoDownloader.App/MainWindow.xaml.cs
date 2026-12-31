using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using VideoDownloader.App.Models;
using VideoDownloader.App.Services;
using VideoDownloader.App.Services.Diagnostics;
using VideoDownloader.App.Services.Download;
using VideoDownloader.App.Services.Settings;
using VideoDownloader.App.Services.YouTube;

namespace VideoDownloader.App;

public partial class MainWindow : Window
{
    private const int MaxUrlsInBatch = 5;
    private const int MaxParallelDownloads = 5;
    private const double PlaylistDetectExpandedHeight = 760;
    private const string FileNamePlaceholderEn = "File will be saved with title from YouTube/RuTube";
    private const string FileNamePlaceholderRu = "Файл сохранится с именем из YouTube/RuTube";

    /// <summary>Short public video for a quick download test when the URL field is left as default or empty.</summary>
    public const string DefaultSampleVideoUrl = "https://www.youtube.com/watch?v=c-lMn7DWt1g";
    private bool _isFileNamePlaceholderActive;
    private bool _ignoreFileNameEmptyTextChangedOnce;

    private bool _uiRussian;
    private bool _skipIfFileExists = true;
    private string? _youTubeCookiesFilePath;
    private bool _useYtDlpForYouTube;
    private string? _temporaryWorkFolder;
    private bool _networkDiagnosticLog;
    private int _youtubeConnectTimeoutSeconds = 120;
    private int _youtubeRequestTimeoutMinutes = 30;
    private int _youtubeHttpRetryCount = 4;
    private int _youtubeMediaFragmentRetryCount = 6;
    private string? _youtubeHttpProxy;
    private bool _youtubePreferEnvironmentProxy = true;
    private bool _youtubeGeoBypassEnabled = true;
    private string? _youtubeGeoBypassCountries;
    private bool _browserProfileCookieImportEnabled;
    private string _browserProfileCookieSource = BrowserProfileCookieSourceValues.Chrome;
    private bool IsSingleMode => ReferenceEquals(UrlModeTabControl.SelectedItem, SingleUrlTabItem);
    private bool IsListMode => ReferenceEquals(UrlModeTabControl.SelectedItem, UrlListTabItem);
    private bool IsPlaylistMode => ReferenceEquals(UrlModeTabControl.SelectedItem, PlaylistUrlTabItem);

    private readonly IVideoDownloadCoordinator _downloadCoordinator;
    private CancellationTokenSource? _downloadCts;
    private readonly ObservableCollection<BatchProgressItem> _batchProgressItems = [];
    private readonly ObservableCollection<UrlFileNameItem> _urlListFileNameItems = [];
    private readonly ObservableCollection<PlaylistVideoItem> _playlistItems = [];
    private CancellationTokenSource? _playlistResolveCts;
    private CancellationTokenSource? _playlistAutoDetectCts;
    private string? _lastResolvedPlaylistUrl;
    private string? _playlistDetectNoticeUrl;
    private object? _tabBeforePlaylist;
    private bool _playlistResolveInProgress;

    private readonly DispatcherTimer _clipboardYoutubeTimer;
    private bool _clipboardYoutubeBaselineCaptured;
    private string? _clipboardYoutubeLastSnapshot;

    public MainWindow()
    {
        InitializeComponent();

        _clipboardYoutubeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(650)
        };
        _clipboardYoutubeTimer.Tick += ClipboardYoutubeTimer_Tick;

        var settings = UserSettingsStore.Load();
        _uiRussian = settings.RussianLanguage;
        _skipIfFileExists = settings.SkipDownloadWhenOutputFileExists;
        _youTubeCookiesFilePath = settings.YouTubeCookiesFilePath;
        _useYtDlpForYouTube = !BuildFlags.NativeYouTubeOnly;
        _temporaryWorkFolder = settings.TemporaryWorkFolder;
        _networkDiagnosticLog = settings.NetworkDiagnosticLog;
        _youtubeConnectTimeoutSeconds = settings.YouTubeConnectTimeoutSeconds;
        _youtubeRequestTimeoutMinutes = settings.YouTubeRequestTimeoutMinutes;
        _youtubeHttpRetryCount = settings.YouTubeHttpRetryCount;
        _youtubeMediaFragmentRetryCount = settings.YouTubeMediaFragmentRetryCount;
        _youtubeHttpProxy = settings.YouTubeHttpProxy;
        _youtubePreferEnvironmentProxy = settings.YouTubePreferEnvironmentProxy;
        _youtubeGeoBypassEnabled = settings.YouTubeGeoBypassEnabled;
        _youtubeGeoBypassCountries = settings.YouTubeGeoBypassCountries;
        _browserProfileCookieImportEnabled = settings.BrowserProfileCookieImportEnabled;
        _browserProfileCookieSource = string.IsNullOrWhiteSpace(settings.BrowserProfileCookieSource)
            ? BrowserProfileCookieSourceValues.Chrome
            : settings.BrowserProfileCookieSource.Trim();
        YouTubeSharedHttp.ApplyUserSettings(settings);
        AppDiagnostics.Configure(_networkDiagnosticLog);
        AppSessionLog.Write(
            "Session",
            $"Application started (extended logging / HTTP+UI audit: {(_networkDiagnosticLog ? "on" : "off")})");
        YouTubeSharedHttp.ApplyCookies(BuildYouTubeCookieSettings());

        UrlTextBox.Text = string.IsNullOrWhiteSpace(settings.Url) ? DefaultSampleVideoUrl : settings.Url;
        OutputFolderTextBox.Text = string.IsNullOrWhiteSpace(settings.OutputFolder)
            ? UserSettingsStore.DefaultOutputFolder()
            : settings.OutputFolder;
        QualityComboBox.SelectedIndex = Math.Clamp(settings.QualityIndex, 0, 3);
        ForceRedownloadCheckBox.IsChecked = settings.ForceRedownload;

        var appData = UserSettingsStore.GetAppDataDirectory();
        var archiveStore = new FileArchiveStore(Path.Combine(appData, "archive.txt"));
        _downloadCoordinator = new DownloadCoordinator(
            new IVideoPlatformExtractor[]
            {
                new YouTubeExtractor(),
                new RuTubeExtractor()
            },
            archiveStore,
            new SmartDownloadEngine());

        Loaded += async (_, _) =>
        {
            try
            {
                AppendLog(_uiRussian
                    ? "Проверяю yt-dlp, ffmpeg и Node.js. Если их нет — скачаю сама."
                    : "Checking yt-dlp, ffmpeg and Node.js. Missing tools will be downloaded.");
                await Services.Tools.ToolBootstrapper.EnsureAsync(
                    msg => Dispatcher.BeginInvoke(new Action(() => AppendLog(msg))),
                    CancellationToken.None,
                    _uiRussian).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppendLog((_uiRussian ? "Не удалось подготовить инструменты: " : "Could not prepare tools: ") + ex.Message);
            }
        };

        Closed += (_, _) =>
        {
            _clipboardYoutubeTimer.Stop();
            AppSessionLog.Write("Session", "Main window closed — saving settings and exiting.");
            var s = new UserSettings
            {
                Url = UrlTextBox.Text,
                OutputFolder = OutputFolderTextBox.Text,
                QualityIndex = Math.Clamp(QualityComboBox.SelectedIndex, 0, 3),
                ForceRedownload = ForceRedownloadCheckBox.IsChecked == true,
                RussianLanguage = _uiRussian,
                SkipDownloadWhenOutputFileExists = _skipIfFileExists,
                YouTubeCookiesFilePath = _youTubeCookiesFilePath,
                UseYtDlpForYouTube = _useYtDlpForYouTube,
                TemporaryWorkFolder = _temporaryWorkFolder,
                NetworkDiagnosticLog = _networkDiagnosticLog,
                YouTubeConnectTimeoutSeconds = _youtubeConnectTimeoutSeconds,
                YouTubeRequestTimeoutMinutes = _youtubeRequestTimeoutMinutes,
                YouTubeHttpRetryCount = _youtubeHttpRetryCount,
                YouTubeMediaFragmentRetryCount = _youtubeMediaFragmentRetryCount,
                YouTubeHttpProxy = _youtubeHttpProxy,
                YouTubePreferEnvironmentProxy = _youtubePreferEnvironmentProxy,
                YouTubeGeoBypassEnabled = _youtubeGeoBypassEnabled,
                YouTubeGeoBypassCountries = _youtubeGeoBypassCountries,
                BrowserProfileCookieImportEnabled = _browserProfileCookieImportEnabled,
                BrowserProfileCookieSource = _browserProfileCookieSource
            };
            UserSettingsStore.Save(s);
        };

        RefreshChromeUi();
        BatchProgressItemsControl.ItemsSource = _batchProgressItems;
        UrlListFileNamesItemsControl.ItemsSource = _urlListFileNameItems;
        PlaylistItemsListBox.ItemsSource = _playlistItems;
        UpdateUrlListFileNameInputs();
     }

    private void MenuFileExit_Click(object sender, RoutedEventArgs e)
    {
        AppSessionLog.Write("Session", "User invoked Exit from File menu.");
        Application.Current.Shutdown();
    }

    private void MenuEditClearLog_Click(object sender, RoutedEventArgs e) =>
        LogTextBox.Clear();

    private void MenuSettingsOpenAppData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = UserSettingsStore.GetAppDataDirectory();
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
            AppSessionLog.Write("UI", $"Opened app data folder: {dir}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                _uiRussian
                    ? $"Не удалось открыть папку:\n{ex.Message}"
                    : $"Could not open folder:\n{ex.Message}",
                _uiRussian ? "Ошибка" : "Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void MenuSettingsOpen_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(
            _uiRussian,
            _skipIfFileExists,
            _youTubeCookiesFilePath,
            _useYtDlpForYouTube,
            _temporaryWorkFolder,
            _networkDiagnosticLog,
            _youtubeConnectTimeoutSeconds,
            _youtubeRequestTimeoutMinutes,
            _youtubeHttpRetryCount,
            _youtubeMediaFragmentRetryCount,
            _youtubeHttpProxy,
            _youtubePreferEnvironmentProxy,
            _youtubeGeoBypassEnabled,
            _youtubeGeoBypassCountries,
            _browserProfileCookieImportEnabled,
            _browserProfileCookieSource,
            journalLog: msg =>
                Dispatcher.BeginInvoke(new Action(() => AppendLog(msg)), DispatcherPriority.Background))
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            _uiRussian = dlg.RussianUi;
            _skipIfFileExists = dlg.SkipDownloadWhenOutputFileExists;
            _youTubeCookiesFilePath = dlg.YouTubeCookiesFilePath;
            _useYtDlpForYouTube = dlg.UseYtDlpForYouTube;
            _temporaryWorkFolder = dlg.TemporaryWorkFolder;
            _networkDiagnosticLog = dlg.NetworkDiagnosticLog;
            _youtubeConnectTimeoutSeconds = dlg.YouTubeConnectTimeoutSeconds;
            _youtubeRequestTimeoutMinutes = dlg.YouTubeRequestTimeoutMinutes;
            _youtubeHttpRetryCount = dlg.YouTubeHttpRetryCount;
            _youtubeMediaFragmentRetryCount = dlg.YouTubeMediaFragmentRetryCount;
            _youtubeHttpProxy = dlg.YouTubeHttpProxy;
            _youtubePreferEnvironmentProxy = dlg.YouTubePreferEnvironmentProxy;
            _youtubeGeoBypassEnabled = dlg.YouTubeGeoBypassEnabled;
            _youtubeGeoBypassCountries = dlg.YouTubeGeoBypassCountries;
            _browserProfileCookieImportEnabled = dlg.BrowserProfileCookieImportEnabled;
            _browserProfileCookieSource = dlg.BrowserProfileCookieSource;
            YouTubeSharedHttp.ApplyUserSettings(new UserSettings
            {
                YouTubeConnectTimeoutSeconds = _youtubeConnectTimeoutSeconds,
                YouTubeRequestTimeoutMinutes = _youtubeRequestTimeoutMinutes,
                YouTubeHttpRetryCount = _youtubeHttpRetryCount,
                YouTubeMediaFragmentRetryCount = _youtubeMediaFragmentRetryCount,
                YouTubeHttpProxy = _youtubeHttpProxy,
                YouTubePreferEnvironmentProxy = _youtubePreferEnvironmentProxy,
                YouTubeGeoBypassEnabled = _youtubeGeoBypassEnabled,
                YouTubeGeoBypassCountries = _youtubeGeoBypassCountries
            });
            AppDiagnostics.Configure(_networkDiagnosticLog);
            AppSessionLog.Write(
                "Settings",
                $"Settings OK — extended logging / audit: {(_networkDiagnosticLog ? "on" : "off")}");
            YouTubeSharedHttp.ApplyCookies(BuildYouTubeCookieSettings());
            RefreshChromeUi();
            if (_isFileNamePlaceholderActive)
            {
                ApplyFileNamePlaceholder();
            }
        }
    }

    private void MenuHelpAbout_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new AboutWindow(_uiRussian) { Owner = this };
        dlg.ShowDialog();
    }

    private void MenuHelpGuide_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new HelpWindow(_uiRussian) { Owner = this };
        dlg.ShowDialog();
    }

    private void RefreshChromeUi()
    {
        Title = "Yurudo";
        HeaderTitleTextBlock.Text = "Yurudo";

        MenuFileRoot.Header = T("_File", "_Файл");
        MenuFileExit.Header = T("_Exit", "_Выход");

        MenuEditRoot.Header = T("_Edit", "_Редактировать");
        MenuEditClearLog.Header = T("Clear log", "Очистить журнал");

        MenuSettingsRoot.Header = T("_Settings", "_Настройки");
        MenuSettingsOpen.Header = T("Settings...", "Настройки...");
        MenuSettingsOpenAppData.Header = T("Open app data folder...", "Папка данных приложения...");

        MenuHelpRoot.Header = T("_Help", "_Помощь");
        MenuHelpGuide.Header = T("Help", "Справка");
        MenuHelpAbout.Header = T("About", "О программе");

        SingleUrlTabItem.Header = T("Video URL", "URL видео");
        UrlListTabItem.Header = T("URL list (max 5)", "Список URL (макс. 5)");
        PlaylistUrlTabItem.Header = T("Playlist URL", "Playlist URL");
        UrlListHintTextBlock.Text = T("One URL per line. Up to 5 links.", "По одной ссылке на строку. Максимум 5 ссылок.");
        PlaylistHintTextBlock.Text = T("Playlist detected. Review and download all items.", "Обнаружен плейлист. Проверьте список и скачайте все элементы.");
        ResolvePlaylistButton.Content = T("Resolve playlist", "Разобрать плейлист");
        ClearPlaylistButton.Content = T("Clear", "Очистить");
        PlaylistStatsTextBlock.Text = T($"Detected videos: {_playlistItems.Count}", $"Найдено роликов: {_playlistItems.Count}");
        OutputFolderLabel.Text = T("Output folder", "Папка для сохранения");
        BrowseFolderButton.Content = T("Browse...", "Обзор...");
        FileNameLabel.Text = T("Optional file name (.mp4)", "Имя файла (.mp4), необязательно");
        QualityLabel.Text = T("Quality", "Качество");
        ForceRedownloadCheckBox.Content = T("Force redownload", "Принудительно перекачать");
        StartButton.Content = T("Start download", "Начать загрузку");
        StopButton.Content = T("Stop", "Стоп");
        StatusTextBlock.Text = T("Ready", "Готово");
        LogGroupBox.Header = T("Log", "Журнал");
        FileNameTextBox.IsEnabled = !IsListMode;
        DownloadProgressBar.Visibility = IsListMode ? Visibility.Collapsed : Visibility.Visible;
        BatchProgressContainer.Visibility = IsListMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateUrlListFileNameInputs();
    }

    private void UrlModeTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (!IsPlaylistMode && UrlModeTabControl.SelectedItem is not null)
        {
            _tabBeforePlaylist = UrlModeTabControl.SelectedItem;
        }

        FileNameTextBox.IsEnabled = !IsListMode;
        DownloadProgressBar.Visibility = IsListMode ? Visibility.Collapsed : Visibility.Visible;
        BatchProgressContainer.Visibility = IsListMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        await AutoDetectPlaylistAsync(UrlTextBox.Text.Trim()).ConfigureAwait(true);
        EnsurePlaylistTabState();
    }

    private void UrlListTextBox_TextChanged(object sender, TextChangedEventArgs e) =>
        _ = HandleUrlListChangedAsync();

    private async Task HandleUrlListChangedAsync()
    {
        UpdateUrlListFileNameInputs();
        var playlistUrl = GetListUrls().FirstOrDefault(TryLooksLikeYouTubePlaylist);
        await AutoDetectPlaylistAsync(playlistUrl).ConfigureAwait(true);
        EnsurePlaylistTabState();
    }

    private void PlaylistUrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_playlistResolveInProgress)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(PlaylistUrlTextBox.Text))
        {
            RemovePlaylistUrlsFromInputs();
            ClearPlaylistTab();
        }
    }

    private void ClearPlaylistButton_Click(object sender, RoutedEventArgs e)
    {
        RemovePlaylistUrlsFromInputs();
        PlaylistUrlTextBox.Text = string.Empty;
        ClearPlaylistTab();
    }

    private async void ResolvePlaylistButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PlaylistUrlTextBox.Text))
        {
            return;
        }

        await ResolvePlaylistIntoUiAsync(PlaylistUrlTextBox.Text.Trim()).ConfigureAwait(true);
    }


    private void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = T("Select output folder", "Выберите папку для сохранения")
        };

        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            OutputFolderTextBox.Text = dlg.FolderName;
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyFileNamePlaceholder();
        _clipboardYoutubeTimer.Start();
    }

    /// <summary>Polls clipboard on the UI thread; when text changes to a parseable YouTube watch URL, fills the single-URL field.</summary>
    private void ClipboardYoutubeTimer_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible || !IsActive || !IsSingleMode || _downloadCts is not null)
        {
            return;
        }

        string? raw = null;
        try
        {
            if (!Clipboard.ContainsText())
            {
                return;
            }

            raw = Clipboard.GetText(TextDataFormat.UnicodeText);
        }
        catch (COMException)
        {
            return;
        }
        catch
        {
            return;
        }

        if (!_clipboardYoutubeBaselineCaptured)
        {
            _clipboardYoutubeLastSnapshot = raw;
            _clipboardYoutubeBaselineCaptured = true;
            return;
        }

        if (string.Equals(raw, _clipboardYoutubeLastSnapshot, StringComparison.Ordinal))
        {
            return;
        }

        _clipboardYoutubeLastSnapshot = raw;

        if (string.IsNullOrWhiteSpace(raw) || !TryExtractPasteableYouTubeUrl(raw, out var ytUrl))
        {
            return;
        }

        var cur = UrlTextBox.Text.Trim();
        if (string.Equals(cur, ytUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        UrlTextBox.Text = ytUrl;
        UrlTextBox.CaretIndex = ytUrl.Length;

        if (AppDiagnostics.LogUiAudit)
        {
            AppSessionLog.Write("UI", $"Clipboard → Video URL field: {ytUrl}");
        }
    }

    /// <summary>Same scope as <see cref="YouTubeExtractor"/> — <c>youtu.be/…</c> or <c>watch?v=</c> only.</summary>
    private static bool TryExtractPasteableYouTubeUrl(string text, out string normalized)
    {
        normalized = "";
        foreach (var candidate in EnumerateLikelyHttpUrls(text))
        {
            if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                continue;
            }

            if (!uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) &&
                !uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            {
                var id = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (string.IsNullOrEmpty(id) || id.Length < 6)
                {
                    continue;
                }

                normalized = uri.ToString();
                return true;
            }

            if (!uri.Query.Contains("v=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var query = uri.Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                if (parts.Length == 2 && parts[0].Equals("v", StringComparison.OrdinalIgnoreCase))
                {
                    var id = Uri.UnescapeDataString(parts[1]);
                    if (string.IsNullOrWhiteSpace(id) || id.Length < 6)
                    {
                        continue;
                    }

                    normalized = uri.ToString();
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateLikelyHttpUrls(string text)
    {
        var t = text.Trim();
        if (t.Length > 0)
        {
            yield return t;
        }

        foreach (var part in t.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Trim();
            if (p.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                yield return p;
            }
        }
    }

    private void FileNameTextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (_isFileNamePlaceholderActive)
        {
            // Clearing the placeholder produces an "empty" TextChanged; skip re-applying placeholder until user types or leaves.
            _ignoreFileNameEmptyTextChangedOnce = true;
            FileNameTextBox.Text = string.Empty;
            FileNameTextBox.ClearValue(ForegroundProperty);
            _isFileNamePlaceholderActive = false;
        }
    }

    private void FileNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(FileNameTextBox.Text))
        {
            return;
        }

        if (_ignoreFileNameEmptyTextChangedOnce)
        {
            _ignoreFileNameEmptyTextChangedOnce = false;
            return;
        }

        ApplyFileNamePlaceholder();
    }

    private void FileNameTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(FileNameTextBox.Text))
        {
            ApplyFileNamePlaceholder();
        }
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        var requests = await BuildRequestsFromUiAsync().ConfigureAwait(true);
        if (requests is null || requests.Count == 0)
        {
            return;
        }

        _downloadCts = new CancellationTokenSource();
        var token = _downloadCts.Token;

        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            StatusTextBlock.Text = T("Starting...", "Запуск…");
            AppendLog(T(
                "Download started — you can press Stop to cancel.",
                "Загрузка начата — можно нажать «Стоп» для отмены."));
            _batchProgressItems.Clear();
            if (IsSingleMode || IsPlaylistMode)
            {
                DownloadProgressBar.Visibility = Visibility.Visible;
                DownloadProgressBar.IsIndeterminate = true;
                DownloadProgressBar.Value = 0;
                BatchProgressContainer.Visibility = Visibility.Collapsed;
                if (requests.Count == 1)
                {
                    await RunSingleDownloadAsync(requests[0], token).ConfigureAwait(true);
                }
                else
                {
                    await RunBatchOverallProgressAsync(requests, token).ConfigureAwait(true);
                }
            }
            else
            {
                StatusTextBlock.Text = T("Processing list...", "Обработка списка…");
                DownloadProgressBar.Visibility = Visibility.Collapsed;
                BatchProgressContainer.Visibility = Visibility.Visible;
                await RunBatchDownloadAsync(requests, token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = T("Cancelled.", "Отменено.");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = T("Failed.", "Ошибка.");
            AppendLog($"Error: {ExceptionFormatting.FormatChain(ex)}");
        }
        finally
        {
            Mouse.OverrideCursor = null;
            DownloadProgressBar.IsIndeterminate = false;
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadCts is null)
        {
            return;
        }

        _downloadCts.Cancel();
        StopButton.IsEnabled = false;
    }

    private async Task RunSingleDownloadAsync(DownloadRequest request, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        var requestWithProgress = request with
        {
            Progress = new Progress<DownloadProgress>(p =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    DownloadProgressBar.IsIndeterminate = false;
                    DownloadProgressBar.Value = p.Fraction;
                }), DispatcherPriority.Background);
            }),
            DiagnosticLog = CreateDiagnosticLogCallback(batchPrefix: null)
        };

        try
        {
            var result = await Task.Run(
                () => _downloadCoordinator.RunAsync(
                    requestWithProgress,
                    msg => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UpdateStatusFromEvent(msg);
                        if (ShouldLogMessage(msg))
                        {
                            AppendLog(msg);
                        }
                    }), DispatcherPriority.Normal),
                    token),
                token).ConfigureAwait(true);

            StatusTextBlock.Text = result.WasAlreadyDownloaded
                ? T("Already downloaded.", "Уже скачано.")
                : T("Completed.", "Готово.");
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 1;
            AppendLog(T(
                $"Saved: URL {request.Url} -> {result.OutputPath}",
                $"Сохранено: ссылка {request.Url} -> {result.OutputPath}"));
            AppendLog($"Final file: {result.OutputPath}");
            AppendLog($"Size: {result.FileSizeBytes} bytes");
            AppendLog(T(
                $"Average speed: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}",
                $"Средняя скорость: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}"));
        }
        catch (YouTubeAccountRequiredException ex)
        {
            StatusTextBlock.Text = T("YouTube sign-in needed.", "Нужен вход в YouTube.");
            DownloadProgressBar.IsIndeterminate = false;
            AppendLog(ex.Message);
            if (!TryPromptYouTubeSignIn())
            {
                StatusTextBlock.Text = T("Failed.", "Ошибка.");
                return;
            }

            RefreshYouTubeCookiePath();
            var retryRequest = requestWithProgress with { YouTubeCookiesFilePath = _youTubeCookiesFilePath };
            try
            {
                var result = await Task.Run(
                    () => _downloadCoordinator.RunAsync(
                        retryRequest,
                        msg => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            UpdateStatusFromEvent(msg);
                            if (ShouldLogMessage(msg))
                            {
                                AppendLog(msg);
                            }
                        }), DispatcherPriority.Normal),
                        token),
                    token).ConfigureAwait(true);

                StatusTextBlock.Text = result.WasAlreadyDownloaded
                    ? T("Already downloaded.", "Уже скачано.")
                    : T("Completed.", "Готово.");
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = 1;
                AppendLog(T(
                    $"Saved: URL {request.Url} -> {result.OutputPath}",
                    $"Сохранено: ссылка {request.Url} -> {result.OutputPath}"));
            }
            catch (Exception retryEx) when (retryEx is not OperationCanceledException)
            {
                StatusTextBlock.Text = T("Failed.", "Ошибка.");
                AppendLog($"Error: {ExceptionFormatting.FormatChain(retryEx)}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusTextBlock.Text = T("Failed.", "Ошибка.");
            DownloadProgressBar.IsIndeterminate = false;
            AppendLog($"Error: {ExceptionFormatting.FormatChain(ex)}");
        }
        finally
        {
            RefreshYouTubeCookiePath();
        }
    }

    private async Task RunBatchDownloadAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken token)
    {
        var total = requests.Count;
        var completed = 0;
        var failed = new ConcurrentBag<string>();
        var accountRequired = new ConcurrentBag<DownloadRequest>();
        using var semaphore = new SemaphoreSlim(Math.Min(MaxParallelDownloads, total));
        var itemProgress = new double[total];

        Dispatcher.Invoke(() =>
        {
            _batchProgressItems.Clear();
            for (var i = 0; i < requests.Count; i++)
            {
                _batchProgressItems.Add(new BatchProgressItem
                {
                    Label = $"[{i + 1}/{total}] {requests[i].Url}",
                    Fraction = 0
                });
            }
        });

        var tasks = requests.Select((request, idx) => Task.Run(async () =>
        {
            await semaphore.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var sw = Stopwatch.StartNew();
                var itemIndex = idx + 1;
                Dispatcher.Invoke(() => AppendLog($"[{itemIndex}/{total}] URL: {request.Url}"));

                var requestWithProgress = request with
                {
                    Progress = new Progress<DownloadProgress>(p =>
                    {
                        itemProgress[idx] = Math.Clamp(p.Fraction, 0d, 1d);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (idx >= 0 && idx < _batchProgressItems.Count)
                            {
                                _batchProgressItems[idx].Fraction = itemProgress[idx];
                            }
                        }), DispatcherPriority.Background);
                    }),
                    DiagnosticLog = CreateDiagnosticLogCallback($"[{itemIndex}/{total}] ")
                };

                var result = await _downloadCoordinator.RunAsync(
                    requestWithProgress,
                    msg => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UpdateStatusFromEvent(msg);
                        if (ShouldLogMessage(msg))
                        {
                            AppendLog($"[{itemIndex}/{total}] {msg}");
                        }
                    }), DispatcherPriority.Normal),
                    token).ConfigureAwait(false);

                Interlocked.Increment(ref completed);
                Dispatcher.Invoke(() =>
                {
                    if (idx >= 0 && idx < _batchProgressItems.Count)
                    {
                        _batchProgressItems[idx].Fraction = 1d;
                    }
                    AppendLog(T(
                        $"Saved: URL {request.Url} -> {result.OutputPath}",
                        $"Сохранено: ссылка {request.Url} -> {result.OutputPath}"));
                    AppendLog($"[{itemIndex}/{total}] Final file: {result.OutputPath}");
                    AppendLog(T(
                        $"[{itemIndex}/{total}] Average speed: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}",
                        $"[{itemIndex}/{total}] Средняя скорость: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}"));
                });
            }
            catch (YouTubeAccountRequiredException ex)
            {
                Interlocked.Increment(ref completed);
                accountRequired.Add(request);
                failed.Add($"[{idx + 1}/{total}] {request.Url}: {ex.Message}");
                Dispatcher.Invoke(() =>
                {
                    if (idx >= 0 && idx < _batchProgressItems.Count)
                    {
                        _batchProgressItems[idx].Fraction = 1d;
                    }
                    AppendLog($"[{idx + 1}/{total}] {ex.Message}");
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref completed);
                failed.Add($"[{idx + 1}/{total}] {request.Url}: {ExceptionFormatting.FormatChain(ex)}");
                Dispatcher.Invoke(() =>
                {
                    if (idx >= 0 && idx < _batchProgressItems.Count)
                    {
                        _batchProgressItems[idx].Fraction = 1d;
                    }
                    AppendLog($"[{idx + 1}/{total}] Error: {ExceptionFormatting.FormatChain(ex)}");
                });
            }
            finally
            {
                semaphore.Release();
            }
        }, token)).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(true);

        var retriedOk = new HashSet<string>(StringComparer.Ordinal);
        if (!accountRequired.IsEmpty && TryPromptYouTubeSignIn())
        {
            RefreshYouTubeCookiePath();
            foreach (var pending in accountRequired)
            {
                try
                {
                    var retryRequest = pending with { YouTubeCookiesFilePath = _youTubeCookiesFilePath };
                    var result = await Task.Run(
                        () => _downloadCoordinator.RunAsync(retryRequest, AppendLog, token),
                        token).ConfigureAwait(true);
                    retriedOk.Add(pending.Url);
                    AppendLog(T(
                        $"Saved: URL {pending.Url} -> {result.OutputPath}",
                        $"Сохранено: ссылка {pending.Url} -> {result.OutputPath}"));
                }
                catch (Exception retryEx) when (retryEx is not OperationCanceledException)
                {
                    AppendLog($"Error: {pending.Url}: {ExceptionFormatting.FormatChain(retryEx)}");
                }
            }
        }

        RefreshYouTubeCookiePath();

        var leftoverFailed = failed.Where(line => retriedOk.All(url => !line.Contains(url, StringComparison.Ordinal))).ToList();
        var failedCount = leftoverFailed.Count;
        var succeededCount = total - failedCount;
        AppendLog(T(
            $"Batch finished: downloaded {succeededCount}, failed {failedCount}. We are done.",
            $"Пакет завершен: докачано {succeededCount}, не докачано {failedCount}. Мы закончили."));

        if (leftoverFailed.Count > 0)
        {
            StatusTextBlock.Text = T("Completed with errors.", "Завершено с ошибками.");
            AppendLog(T("Some URLs failed:", "Часть ссылок завершилась с ошибкой:"));
            foreach (var line in leftoverFailed)
            {
                AppendLog(line);
            }

            return;
        }

        StatusTextBlock.Text = T("Completed.", "Готово.");
    }

    private async Task RunBatchOverallProgressAsync(IReadOnlyList<DownloadRequest> requests, CancellationToken token)
    {
        var total = requests.Count;
        var completed = 0;
        var failed = new ConcurrentBag<string>();
        var accountRequired = new ConcurrentBag<DownloadRequest>();
        using var semaphore = new SemaphoreSlim(Math.Min(MaxParallelDownloads, total));

        var tasks = requests.Select((request, idx) => Task.Run(async () =>
        {
            await semaphore.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var sw = Stopwatch.StartNew();
                var itemIndex = idx + 1;
                Dispatcher.Invoke(() => AppendLog($"[{itemIndex}/{total}] URL: {request.Url}"));

                var requestWithProgress = request with
                {
                    Progress = new Progress<DownloadProgress>(p =>
                    {
                        var done = Volatile.Read(ref completed);
                        var value = Math.Clamp((done + p.Fraction) / total, 0d, 1d);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            DownloadProgressBar.IsIndeterminate = false;
                            DownloadProgressBar.Value = value;
                        }), DispatcherPriority.Background);
                    }),
                    DiagnosticLog = CreateDiagnosticLogCallback($"[{itemIndex}/{total}] ")
                };

                var result = await _downloadCoordinator.RunAsync(
                    requestWithProgress,
                    msg => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UpdateStatusFromEvent(msg);
                        if (ShouldLogMessage(msg))
                        {
                            AppendLog($"[{itemIndex}/{total}] {msg}");
                        }
                    }), DispatcherPriority.Normal),
                    token).ConfigureAwait(false);

                Interlocked.Increment(ref completed);
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = Math.Clamp((double)Volatile.Read(ref completed) / total, 0d, 1d);
                    AppendLog(T(
                        $"Saved: URL {request.Url} -> {result.OutputPath}",
                        $"Сохранено: ссылка {request.Url} -> {result.OutputPath}"));
                    AppendLog($"[{itemIndex}/{total}] Final file: {result.OutputPath}");
                    AppendLog(T(
                        $"[{itemIndex}/{total}] Average speed: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}",
                        $"[{itemIndex}/{total}] Средняя скорость: {FormatAverageSpeed(result.FileSizeBytes, sw.Elapsed)}"));
                });
            }
            catch (YouTubeAccountRequiredException ex)
            {
                Interlocked.Increment(ref completed);
                accountRequired.Add(request);
                failed.Add($"[{idx + 1}/{total}] {request.Url}: {ex.Message}");
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = Math.Clamp((double)Volatile.Read(ref completed) / total, 0d, 1d);
                    AppendLog($"[{idx + 1}/{total}] {ex.Message}");
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref completed);
                failed.Add($"[{idx + 1}/{total}] {request.Url}: {ExceptionFormatting.FormatChain(ex)}");
                Dispatcher.Invoke(() =>
                {
                    DownloadProgressBar.Value = Math.Clamp((double)Volatile.Read(ref completed) / total, 0d, 1d);
                    AppendLog($"[{idx + 1}/{total}] Error: {ExceptionFormatting.FormatChain(ex)}");
                });
            }
            finally
            {
                semaphore.Release();
            }
        }, token)).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(true);

        var retriedOk = new HashSet<string>(StringComparer.Ordinal);
        if (!accountRequired.IsEmpty && TryPromptYouTubeSignIn())
        {
            RefreshYouTubeCookiePath();
            foreach (var pending in accountRequired)
            {
                try
                {
                    var retryRequest = pending with { YouTubeCookiesFilePath = _youTubeCookiesFilePath };
                    var result = await Task.Run(
                        () => _downloadCoordinator.RunAsync(retryRequest, AppendLog, token),
                        token).ConfigureAwait(true);
                    retriedOk.Add(pending.Url);
                    AppendLog(T(
                        $"Saved: URL {pending.Url} -> {result.OutputPath}",
                        $"Сохранено: ссылка {pending.Url} -> {result.OutputPath}"));
                }
                catch (Exception retryEx) when (retryEx is not OperationCanceledException)
                {
                    AppendLog($"Error: {pending.Url}: {ExceptionFormatting.FormatChain(retryEx)}");
                }
            }
        }

        RefreshYouTubeCookiePath();

        var leftoverFailed = failed.Where(line => retriedOk.All(url => !line.Contains(url, StringComparison.Ordinal))).ToList();
        var failedCount = leftoverFailed.Count;
        var succeededCount = total - failedCount;
        AppendLog(T(
            $"Batch finished: downloaded {succeededCount}, failed {failedCount}. We are done.",
            $"Пакет завершен: докачано {succeededCount}, не докачано {failedCount}. Мы закончили."));

        if (leftoverFailed.Count > 0)
        {
            StatusTextBlock.Text = T("Completed with errors.", "Завершено с ошибками.");
            AppendLog(T("Some URLs failed:", "Часть ссылок завершилась с ошибкой:"));
            foreach (var line in leftoverFailed)
            {
                AppendLog(line);
            }

            return;
        }

        StatusTextBlock.Text = T("Completed.", "Готово.");
        DownloadProgressBar.Value = 1;
    }

    private async Task<List<DownloadRequest>?> BuildRequestsFromUiAsync()
    {
        var folder = OutputFolderTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder))
        {
            MessageBox.Show(
                T("Output folder is required.", "Укажите папку для сохранения."),
                T("Validation", "Проверка"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        var qualityText = (QualityComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? "best";
        var quality = qualityText switch
        {
            "1440" => DownloadQuality.Q1440,
            "1080" => DownloadQuality.Q1080,
            "720" => DownloadQuality.Q720,
            _ => DownloadQuality.Best
        };

        if (IsSingleMode)
        {
            var urlText = UrlTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(urlText))
            {
                urlText = DefaultSampleVideoUrl;
                UrlTextBox.Text = DefaultSampleVideoUrl;
            }

            if (!Uri.TryCreate(urlText, UriKind.Absolute, out var url))
            {
                MessageBox.Show(
                    T("Invalid URL.", "Некорректный URL."),
                    T("Validation", "Проверка"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            if (TryLooksLikeYouTubePlaylist(url.ToString()))
            {
                _tabBeforePlaylist = SingleUrlTabItem;
                PlaylistUrlTabItem.Visibility = Visibility.Visible;
                PlaylistUrlTextBox.Text = url.ToString();
                UrlModeTabControl.SelectedItem = PlaylistUrlTabItem;
                MessageBox.Show(
                    T("Playlist URL detected. Use the Playlist URL tab to resolve and download items.",
                      "Обнаружена ссылка на плейлист. Используйте вкладку Playlist URL для разбора и скачивания."),
                    T("Validation", "Проверка"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return null;
            }

            var fileName = _isFileNamePlaceholderActive || string.IsNullOrWhiteSpace(FileNameTextBox.Text)
                ? null
                : FileNameTextBox.Text.Trim();

            if (fileName is not null && !fileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    T("File name must end with .mp4", "Имя файла должно заканчиваться на .mp4"),
                    T("Validation", "Проверка"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            return
            [
                CreateRequest(url.ToString(), folder, fileName, quality)
            ];
        }

        if (IsPlaylistMode)
        {
            if (_playlistItems.Count == 0)
            {
                MessageBox.Show(
                    T("Playlist is empty. Click 'Resolve playlist' first.", "Плейлист пуст. Сначала нажмите 'Разобрать плейлист'."),
                    T("Validation", "Проверка"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            return _playlistItems
                .Select(x => CreateRequest(x.Url, folder, null, quality))
                .ToList();
        }

        var urls = GetListUrls();

        if (urls.Count == 0)
        {
            MessageBox.Show(
                T("Paste at least one URL in URL list.", "Вставьте хотя бы один URL в список."),
                T("Validation", "Проверка"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        if (urls.Count > MaxUrlsInBatch)
        {
            MessageBox.Show(
                T($"Maximum {MaxUrlsInBatch} URLs per batch.", $"Максимум {MaxUrlsInBatch} ссылок за раз."),
                T("Validation", "Проверка"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        var invalid = urls.FirstOrDefault(x => !Uri.TryCreate(x, UriKind.Absolute, out _));
        if (invalid is not null)
        {
            MessageBox.Show(
                T($"Invalid URL in list: {invalid}", $"Некорректный URL в списке: {invalid}"),
                T("Validation", "Проверка"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        var playlistUrl = urls.FirstOrDefault(TryLooksLikeYouTubePlaylist);
        if (!string.IsNullOrWhiteSpace(playlistUrl))
        {
            _tabBeforePlaylist = UrlListTabItem;
            await AutoDetectPlaylistAsync(playlistUrl).ConfigureAwait(true);
            UrlModeTabControl.SelectedItem = PlaylistUrlTabItem;
            MessageBox.Show(
                T("Playlist URL detected in list. Review parsed items in Playlist URL tab and start download there.",
                  "В списке обнаружена ссылка на плейлист. Проверьте разобранные элементы во вкладке Playlist URL и запускайте загрузку оттуда."),
                T("Validation", "Проверка"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return null;
        }

        var requests = new List<DownloadRequest>();
        for (var i = 0; i < urls.Count; i++)
        {
            var customName = i < _urlListFileNameItems.Count
                ? NormalizeListFileName(_urlListFileNameItems[i].FileName)
                : null;
            if (customName is not null && !customName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    T($"File name must end with .mp4 (item {i + 1})", $"Имя файла должно заканчиваться на .mp4 (элемент {i + 1})"),
                    T("Validation", "Проверка"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            requests.Add(CreateRequest(urls[i], folder, customName, quality));
        }

        return requests;
    }

    private Action<string>? CreateDiagnosticLogCallback(string? batchPrefix)
    {
        if (!_networkDiagnosticLog)
        {
            return null;
        }

        return msg =>
        {
            var line = string.IsNullOrEmpty(batchPrefix) ? msg : batchPrefix + msg;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                AppendLog(line);
            }), DispatcherPriority.Background);
        };
    }

    private static void AppendLineToAppLogFile(string line) =>
        AppSessionLog.AppendRawLine(line);

    private void AppendLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}";
        LogTextBox.AppendText(line);
        LogTextBox.ScrollToEnd();
        AppendLineToAppLogFile(line);
    }

    private static bool ShouldLogMessage(string message) =>
        !message.StartsWith("PROGRESS:", StringComparison.OrdinalIgnoreCase);

    private void UpdateStatusFromEvent(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var text = message.Trim();
        var low = text.ToLowerInvariant();

        if (low.Contains("resolving video metadata"))
        {
            StatusTextBlock.Text = T("Fetching video info...", "Получение данных о видео…");
            return;
        }

        if (low.Contains("downloading media"))
        {
            StatusTextBlock.Text = T("Downloading...", "Скачивание...");
            return;
        }

        if (low.Contains("mux") || low.Contains("merge") || low.Contains("ffmpeg") || low.Contains("convert"))
        {
            StatusTextBlock.Text = T("Converting...", "Конвертируем...");
            return;
        }

        if (low.Contains("playlist"))
        {
            StatusTextBlock.Text = T("Parsing playlist...", "Разбираем плейлист...");
            return;
        }

        if (low.StartsWith("extractor:") || low.Contains("video id:") || low.Contains("resolved title:"))
        {
            StatusTextBlock.Text = T("Preparing...", "Подготовка...");
            return;
        }

        if (low.Contains("download") || low.StartsWith("url:") || low.Contains("saved:") || low.Contains("final file:"))
        {
            StatusTextBlock.Text = T("Downloading...", "Скачивание...");
        }
    }

    private static string FormatAverageSpeed(long sizeBytes, TimeSpan elapsed)
    {
        var sec = Math.Max(elapsed.TotalSeconds, 0.001);
        var mbps = sizeBytes / 1024d / 1024d / sec;
        return $"{mbps:F2} MB/s";
    }

    private void ApplyFileNamePlaceholder()
    {
        FileNameTextBox.Text = _uiRussian
            ? FileNamePlaceholderRu
            : FileNamePlaceholderEn;
        FileNameTextBox.Foreground = System.Windows.Media.Brushes.Gray;
        _isFileNamePlaceholderActive = true;
    }

    private string T(string en, string ru) =>
        _uiRussian ? ru : en;

    private void UpdateUrlListFileNameInputs()
    {
        var urls = GetListUrls();
        var existingByUrl = _urlListFileNameItems.ToDictionary(x => x.Url, x => x.FileName, StringComparer.Ordinal);
        _urlListFileNameItems.Clear();
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            existingByUrl.TryGetValue(url, out var fileName);
            _urlListFileNameItems.Add(new UrlFileNameItem
            {
                Url = url,
                FileName = fileName ?? string.Empty,
                Label = BuildListFileNameLabel(i + 1)
            });
        }

        UrlListHintTextBlock.Text = T(
            $"One URL per line. Up to {MaxUrlsInBatch} links. Detected: {urls.Count}.",
            $"По одной ссылке на строку. Максимум {MaxUrlsInBatch} ссылок. Обнаружено: {urls.Count}.");
    }

    private void RebuildUrlListItemLabels()
    {
        for (var i = 0; i < _urlListFileNameItems.Count; i++)
        {
            _urlListFileNameItems[i].Label = BuildListFileNameLabel(i + 1);
        }
    }

    private string BuildListFileNameLabel(int index)
    {
        if (index == 1)
        {
            return T("Optional file name (.mp4)", "Имя файла (.mp4), необязательно");
        }

        return T($"Optional file name {index} (.mp4)", $"Имя файла {index} (.mp4), необязательно");
    }

    private List<string> GetListUrls() =>
        (UrlListTextBox?.Text ?? string.Empty)
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string? NormalizeListFileName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private async Task AutoDetectPlaylistAsync(string? candidateUrl)
    {
        if (string.IsNullOrWhiteSpace(candidateUrl) || !TryLooksLikeYouTubePlaylist(candidateUrl))
        {
            return;
        }

        PlaylistUrlTabItem.Visibility = Visibility.Visible;
        if (!IsPlaylistMode && UrlModeTabControl.SelectedItem is not null)
        {
            _tabBeforePlaylist = UrlModeTabControl.SelectedItem;
        }
        if (!string.Equals(PlaylistUrlTextBox.Text, candidateUrl, StringComparison.OrdinalIgnoreCase))
        {
            PlaylistUrlTextBox.Text = candidateUrl;
        }
        UrlModeTabControl.SelectedItem = PlaylistUrlTabItem;

        if (string.Equals(_lastResolvedPlaylistUrl, candidateUrl, StringComparison.OrdinalIgnoreCase) && _playlistItems.Count > 0)
        {
            return;
        }

        _playlistAutoDetectCts?.Cancel();
        _playlistAutoDetectCts?.Dispose();
        _playlistAutoDetectCts = new CancellationTokenSource();
        var autoDetectToken = _playlistAutoDetectCts.Token;

        if (!string.Equals(_playlistDetectNoticeUrl, candidateUrl, StringComparison.OrdinalIgnoreCase))
        {
            _playlistDetectNoticeUrl = candidateUrl;
            EnsureWindowHeightForPlaylistNotice();
            AppendLog(T(
                "Detected playlist URL. Parsing playlist can take time for large playlists. Please wait...",
                "Обнаружена ссылка на плейлист. Разбор может занять время для больших плейлистов. Пожалуйста, подождите..."));
            LogTextBox.CaretIndex = LogTextBox.Text.Length;
            LogTextBox.Focus();
            LogTextBox.ScrollToEnd();
        }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        try
        {
            // Allow URL textbox + tab switch to render before heavy playlist resolve starts.
            await Task.Delay(180, autoDetectToken).ConfigureAwait(true);
            if (autoDetectToken.IsCancellationRequested)
            {
                return;
            }

            await ResolvePlaylistIntoUiAsync(candidateUrl).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // ignore rapid re-paste/retype of playlist URL
        }
    }

    private void EnsureWindowHeightForPlaylistNotice()
    {
        if (WindowState == WindowState.Maximized)
        {
            return;
        }

        var maxAllowed = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 24);
        var target = Math.Min(maxAllowed, PlaylistDetectExpandedHeight);
        if (Height < target)
        {
            Height = target;
        }
    }

    private async Task ResolvePlaylistIntoUiAsync(string playlistUrl)
    {
        _playlistResolveCts?.Cancel();
        _playlistResolveCts?.Dispose();
        _playlistResolveCts = new CancellationTokenSource();
        var token = _playlistResolveCts.Token;

        _playlistResolveInProgress = true;
        ResolvePlaylistButton.IsEnabled = false;
        ClearPlaylistButton.IsEnabled = false;
        PlaylistStatsTextBlock.Text = T("Resolving playlist...", "Разбор плейлиста...");
        var spinner = new[] { "|", "/", "-", "\\" };
        var spinnerIndex = 0;
        var spinnerTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(220), DispatcherPriority.Background, (_, _) =>
        {
            if (_playlistResolveInProgress)
            {
                var suffix = spinner[spinnerIndex++ % spinner.Length];
                PlaylistStatsTextBlock.Text = T($"Resolving playlist... {suffix}", $"Разбор плейлиста... {suffix}");
            }
        }, Dispatcher);

        try
        {
            var progress = new Progress<int>(count =>
            {
                if (count <= 0)
                {
                    return;
                }

                PlaylistStatsTextBlock.Text = T(
                    $"Resolving playlist... found so far: {count}",
                    $"Разбор плейлиста... найдено: {count}");
            });

            var urls = await ResolvePlaylistVideoUrlsAsync(playlistUrl, token, progress).ConfigureAwait(true);

            _playlistItems.Clear();
            foreach (var url in urls)
            {
                _playlistItems.Add(new PlaylistVideoItem { Url = url });
            }

            _lastResolvedPlaylistUrl = playlistUrl;
            PlaylistStatsTextBlock.Text = T($"Detected videos: {_playlistItems.Count}", $"Найдено роликов: {_playlistItems.Count}");
            AppendLog(T($"Playlist parsed: {_playlistItems.Count} videos.", $"Плейлист разобран: {_playlistItems.Count} роликов."));
            AppendLog(T(
                "Note: repeated parsing of the same YouTube playlist URL may return different item counts because YouTube responses are not always stable.",
                "Примечание: при повторном разборе одного и того же URL плейлиста YouTube количество элементов может отличаться из-за нестабильной выдачи YouTube."));
        }
        catch (OperationCanceledException)
        {
            PlaylistStatsTextBlock.Text = T("Playlist resolve cancelled.", "Разбор плейлиста отменен.");
        }
        catch (Exception ex)
        {
            PlaylistStatsTextBlock.Text = T("Playlist resolve failed.", "Ошибка разбора плейлиста.");
            AppendLog($"Error: {ExceptionFormatting.FormatChain(ex)}");
        }
        finally
        {
            spinnerTimer.Stop();
            _playlistResolveInProgress = false;
            ResolvePlaylistButton.IsEnabled = true;
            ClearPlaylistButton.IsEnabled = true;
        }
    }

    private void EnsurePlaylistTabState()
    {
        if (UrlModeTabControl is null || UrlTextBox is null)
        {
            return;
        }

        var singlePlaylist = TryLooksLikeYouTubePlaylist(UrlTextBox.Text.Trim());
        var listPlaylist = GetListUrls().Any(TryLooksLikeYouTubePlaylist);
        if (singlePlaylist || listPlaylist)
        {
            return;
        }

        ClearPlaylistTab();
    }

    private void ClearPlaylistTab()
    {
        if (PlaylistUrlTabItem is null || PlaylistStatsTextBlock is null || UrlModeTabControl is null)
        {
            return;
        }

        _playlistResolveCts?.Cancel();
        _playlistResolveCts?.Dispose();
        _playlistResolveCts = null;
        _playlistAutoDetectCts?.Cancel();
        _playlistAutoDetectCts?.Dispose();
        _playlistAutoDetectCts = null;
        _lastResolvedPlaylistUrl = null;
        _playlistDetectNoticeUrl = null;
        if (PlaylistUrlTextBox is not null && !string.IsNullOrEmpty(PlaylistUrlTextBox.Text))
        {
            PlaylistUrlTextBox.Text = string.Empty;
        }
        _playlistItems.Clear();
        PlaylistStatsTextBlock.Text = T("Detected videos: 0", "Найдено роликов: 0");
        PlaylistUrlTabItem.Visibility = Visibility.Collapsed;
        if (IsPlaylistMode)
        {
            if (_tabBeforePlaylist is not null &&
                !ReferenceEquals(_tabBeforePlaylist, PlaylistUrlTabItem))
            {
                UrlModeTabControl.SelectedItem = _tabBeforePlaylist;
            }
            else
            {
                UrlModeTabControl.SelectedItem = string.IsNullOrWhiteSpace(UrlListTextBox.Text)
                    ? SingleUrlTabItem
                    : UrlListTabItem;
            }
        }
    }

    private void RemovePlaylistUrlsFromInputs()
    {
        if (UrlTextBox is not null && TryLooksLikeYouTubePlaylist(UrlTextBox.Text.Trim()))
        {
            UrlTextBox.Text = DefaultSampleVideoUrl;
        }

        if (UrlListTextBox is null)
        {
            return;
        }

        var urls = GetListUrls();
        var filtered = urls.Where(x => !TryLooksLikeYouTubePlaylist(x)).ToList();
        if (filtered.Count == urls.Count)
        {
            return;
        }

        UrlListTextBox.Text = string.Join(Environment.NewLine, filtered);
        UpdateUrlListFileNameInputs();
    }

    private UserSettings BuildYouTubeCookieSettings() =>
        new()
        {
            YouTubeCookiesFilePath = _youTubeCookiesFilePath,
            BrowserProfileCookieImportEnabled = _browserProfileCookieImportEnabled,
            BrowserProfileCookieSource = _browserProfileCookieSource
        };

    private void RefreshYouTubeCookiePath()
    {
        try
        {
            var settings = UserSettingsStore.Load();
            if (!string.IsNullOrWhiteSpace(settings.YouTubeCookiesFilePath))
            {
                _youTubeCookiesFilePath = settings.YouTubeCookiesFilePath;
            }
        }
        catch
        {
            // Keep the in-memory path for this session.
        }
    }

    private bool TryPromptYouTubeSignIn()
    {
        var dlg = new YouTubeCookieWebViewWindow(_uiRussian, autoSaveToAppData: true)
        {
            Owner = this
        };
        return dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.ExportedCookiePath);
    }

    private DownloadRequest CreateRequest(string url, string folder, string? fileName, DownloadQuality quality) =>
        new(
            url,
            folder,
            fileName,
            quality,
            ForceRedownloadCheckBox.IsChecked == true,
            _uiRussian)
        {
            SkipDownloadWhenOutputFileExists = _skipIfFileExists,
            UseYtDlpForYouTube = !BuildFlags.NativeYouTubeOnly,
            YouTubeCookiesFilePath = _youTubeCookiesFilePath,
            BrowserProfileCookieImportEnabled = _browserProfileCookieImportEnabled,
            BrowserProfileCookieSource = _browserProfileCookieSource,
            TemporaryWorkFolder = _temporaryWorkFolder
        };

    private static bool TryLooksLikeYouTubePlaylist(string inputUrl)
    {
        if (!Uri.TryCreate(inputUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host;
        if (!host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) &&
            !host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var q = uri.Query;
        return q.Contains("list=", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.Contains("/playlist", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<List<string>> ResolvePlaylistVideoUrlsAsync(string playlistUrl, CancellationToken cancellationToken, IProgress<int>? progress = null)
    {
        var client = new YouTubePlaylistClient();
        return await client.GetWatchUrlsAsync(playlistUrl, progress, cancellationToken).ConfigureAwait(true);
    }

    private sealed class BatchProgressItem : INotifyPropertyChanged
    {
        private double _fraction;
        private string _label = string.Empty;

        public string Label
        {
            get => _label;
            set
            {
                if (_label == value)
                {
                    return;
                }

                _label = value;
                OnPropertyChanged();
            }
        }

        public double Fraction
        {
            get => _fraction;
            set
            {
                if (Math.Abs(_fraction - value) < 0.0001)
                {
                    return;
                }

                _fraction = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class UrlFileNameItem : INotifyPropertyChanged
    {
        private string _url = string.Empty;
        private string _label = string.Empty;
        private string _fileName = string.Empty;

        public string Url
        {
            get => _url;
            set
            {
                if (_url == value)
                {
                    return;
                }

                _url = value;
                OnPropertyChanged();
            }
        }

        public string Label
        {
            get => _label;
            set
            {
                if (_label == value)
                {
                    return;
                }

                _label = value;
                OnPropertyChanged();
            }
        }

        public string FileName
        {
            get => _fileName;
            set
            {
                if (_fileName == value)
                {
                    return;
                }

                _fileName = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class PlaylistVideoItem
    {
        public string Url { get; init; } = string.Empty;
    }
}