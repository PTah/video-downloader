using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Navigation;

namespace VideoDownloader.App;

public partial class HelpWindow : Window
{
    public HelpWindow(bool russianUi)
    {
        InitializeComponent();
        Title = russianUi ? "Справка" : "Help";
        OkButton.Content = "OK";
        BuildDocument(russianUi);
    }

    private void BuildDocument(bool ru)
    {
        var doc = new FlowDocument();

        var h0 = H(ru
            ? "YouTube: нативный движок"
            : "YouTube: native engine");
        h0.Margin = new Thickness(0, 0, 0, 4);
        doc.Blocks.Add(h0);
        doc.Blocks.Add(P(ru
            ? "Эта сборка качает YouTube со страницы ролика и через Innertube (клиент VISIONOS и запасные профили). Для склейки DASH (отдельное видео + аудио) в один .mp4 нужен ffmpeg (stream copy)."
            : "This build downloads YouTube from the watch page and Innertube (VISIONOS plus fallbacks). ffmpeg is required to mux DASH (separate video+audio) into a single .mp4 (stream copy)."));

        doc.Blocks.Add(H(ru ? "ffmpeg" : "ffmpeg"));
        doc.Blocks.Add(P(ru
            ? "Удобная portable-схема: положить рядом с приложением .\\tools\\ffmpeg.exe. Также поддерживается ffmpeg в системном PATH."
            : "Portable layout: place .\\tools\\ffmpeg.exe next to the app. A system ffmpeg on PATH also works."));

        doc.Blocks.Add(H(ru ? "RuTube" : "RuTube"));
        doc.Blocks.Add(P(ru
            ? "Для RuTube используется отдельный клиент HLS; ffmpeg нужен для финальной склейки, если сценарий это требует."
            : "RuTube uses a separate HLS client; ffmpeg is used when the scenario requires a final mux."));

        doc.Blocks.Add(H(ru ? "Настройки: общее" : "Settings: general"));
        doc.Blocks.Add(P(ru
            ? "Язык интерфейса, пропуск загрузки если целевой .mp4 уже существует, папка вывода, качество (720 / 1080 / 1440 / best), принудительная перезагрузка, опциональная временная папка для загрузок и обработки."
            : "UI language, skip when target .mp4 already exists, output folder, quality (720 / 1080 / 1440 / best), force redownload, optional temp folder for downloads and processing."));

        doc.Blocks.Add(H(ru ? "Где хранятся настройки и журнал" : "Where settings and logs live"));
        doc.Blocks.Add(P(ru
            ? "Файл настроек и журнал не лежат рядом с .exe. Папка: %LocalAppData%\\Yurudo\\ (settings.json, archive.txt и др.). Журнал dl_app.log пишется рядом с Yurudo.exe. Через меню «Настройки» → «Открыть папку данных приложения…» можно открыть каталог в Проводнике."
            : "Settings and logs are not next to the .exe. Folder: %LocalAppData%\\Yurudo\\ (settings.json, archive.txt, etc.). dl_app.log is written next to Yurudo.exe. Use Settings → Open app data folder… to open it in Explorer."));

        doc.Blocks.Add(H(ru ? "Cookies для YouTube (по желанию)" : "YouTube cookies (optional)"));
        doc.Blocks.Add(P(ru
            ? "Для части роликов (возраст, регион, вход в аккаунт) нужны актуальные cookies. Проще всего: «Вход в YouTube…» — встроенный браузер (WebView2), войти при необходимости и сохранить файл Netscape."
            : "Some videos (age-gating, region, signed-in content) need fresh cookies. Easiest: «Sign in (browser)…» — built-in WebView2, sign in if needed, save a Netscape cookie file."));
        doc.Blocks.Add(P(ru
            ? "Либо укажите готовый cookies.txt (Netscape) вручную — «Обзор…». Для WebView2 на ПК нужен Microsoft Edge WebView2 Runtime (Evergreen), обычно уже установлен вместе с Edge."
            : "Or point to an existing Netscape cookies.txt via «Browse…». WebView2 requires the Microsoft Edge WebView2 Runtime (Evergreen), commonly installed with Edge."));
        doc.Blocks.Add(P(ru
            ? "Дополнительно (Windows): можно включить объединение с cookies локального профиля Chrome или Edge (профиль Default). Галочка по умолчанию выключена. Перед чтением базы закройте браузер, если файл Cookies занят."
            : "Optional (Windows): merge cookies from the local Chrome or Edge profile (Default only). The checkbox is off by default. Close the browser if the Cookies database is locked before reading."));
        doc.Blocks.Add(P(ru
            ? "Кнопка «Проверить файл cookies» запускает разбор Netscape, пробу GET www.youtube.com и короткую нативную проверку Innertube (как перед скачиванием)."
            : "«Test cookies file» parses the Netscape file, probes GET https://www.youtube.com/, and runs a short native Innertube check (similar to a real download)."));

        doc.Blocks.Add(H(ru ? "Настройки: YouTube (нативный) HTTP" : "Settings: YouTube (native) HTTP"));
        doc.Blocks.Add(P(ru
            ? "Таймаут подключения (TCP+TLS), таймаут всего запроса, число повторов HTTP для Innertube/страниц, повторы для медиа-чанков googlevideo. Увеличивайте на медленных или нестабильных сетях."
            : "Connect timeout (TCP+TLS), overall request timeout, HTTP retries for Innertube/pages, per-chunk retries for googlevideo media. Increase on slow or unstable networks."));
        doc.Blocks.Add(P(ru
            ? "Поле HTTP-прокси (как у yt-dlp --proxy), только HTTP(S). SOCKS в этом поле не поддерживается — используйте HTTP-порт клиента VPN или системную маршрутизацию. Если включено «также переменные среды» и поле прокси пустое, читаются HTTPS_PROXY / HTTP_PROXY."
            : "HTTP(S) proxy field (yt-dlp-style); SOCKS is not supported there — use an HTTP port from your VPN app or system routing. When «environment proxy» is enabled and the field is empty, HTTPS_PROXY / HTTP_PROXY are used."));
        doc.Blocks.Add(P(ru
            ? "Гео-обход: при включении приложение расширяет запросы Innertube несколькими кодами региона gl (для части клиентов). Список стран через запятую (ISO) необязателен — пусто означает встроенный список. Это не замена VPN: жёсткие блокировки решают прокси и при необходимости cookies."
            : "Geo bypass: when enabled, the app expands Innertube calls with multiple gl region codes (for supported clients). The comma-separated ISO list is optional — empty uses a built-in list. This is not a full VPN substitute; hard blocks may still need proxy and/or cookies."));

        doc.Blocks.Add(H(ru ? "Расширенное логирование" : "Extended logging"));
        doc.Blocks.Add(P(ru
            ? "Опция расширенного логирования пишет подробности в dl_app.log (HTTP, этапы теста cookies и т.д.)."
            : "Extended logging writes more detail to dl_app.log (HTTP, cookie test phases, etc.)."));

        doc.Blocks.Add(H(ru ? "Сборка yt-dlp" : "yt-dlp build mode"));
        doc.Blocks.Add(P(ru
            ? BuildFlags.NativeYouTubeOnly
                ? "В этой сборке YouTube всегда обрабатывается нативным движком; режим yt-dlp для YouTube отключён."
                : "При необходимости можно включить резервный режим yt-dlp для YouTube (нужны yt-dlp, ffmpeg, node) — см. README.md / README_ENG.md в репозитории."
            : BuildFlags.NativeYouTubeOnly
                ? "This build always uses the native YouTube engine; yt-dlp mode for YouTube is not available."
                : "You can enable optional yt-dlp fallback for YouTube (requires yt-dlp, ffmpeg, node) — see README_ENG.md / README.md in the repo."));

        doc.Blocks.Add(H(ru ? "Ссылки" : "Links"));
        doc.Blocks.Add(MakeLinkParagraph("ffmpeg (Windows builds)", "https://github.com/GyanD/codexffmpeg/releases"));
        doc.Blocks.Add(MakeLinkParagraph(
            ru ? "WebView2 Runtime (скачать)" : "WebView2 Runtime (download)",
            "https://developer.microsoft.com/ru-ru/microsoft-edge/webview2/?form=MA13LH"));

        HelpRichTextBox.Document = doc;
    }

    private static Paragraph H(string text) =>
        new(new Bold(new Run(text))) { Margin = new Thickness(0, 10, 0, 4) };

    private static Paragraph P(string text) =>
        new(new Run(text)) { Margin = new Thickness(0, 0, 0, 6), TextIndent = 0 };

    private static Paragraph MakeLinkParagraph(string label, string url)
    {
        var p = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
        var link = new Hyperlink(new Run($"{label}: {url}"))
        {
            NavigateUri = new Uri(url)
        };
        link.RequestNavigate += Hyperlink_RequestNavigate;
        p.Inlines.Add(link);
        return p;
    }

    private static void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
