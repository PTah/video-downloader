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

        doc.Blocks.Add(H(ru ? "Как пользоваться" : "How to use"));
        doc.Blocks.Add(P(ru
            ? "Запустите Yurudo.exe, вставьте ссылку и нажмите скачать. Расширение Chrome для окна программы не нужно. Открытые ролики качаются без входа в YouTube."
            : "Start Yurudo.exe, paste a link, and click download. The Chrome extension is not required for this window. Public videos download without a YouTube login."));

        var h0 = H(ru
            ? "YouTube: yt-dlp"
            : "YouTube: yt-dlp");
        h0.Margin = new Thickness(0, 0, 0, 4);
        doc.Blocks.Add(h0);
        doc.Blocks.Add(P(ru
            ? "Программа сама скачивает и обновляет yt-dlp, ffmpeg и Node.js. Отдельно ставить их и открывать PowerShell не нужно. Если yt-dlp не справится, Юрудо пробует встроенный движок."
            : "The app downloads and updates yt-dlp, ffmpeg, and Node.js. You do not need PowerShell or a separate install. If yt-dlp fails, Yurudo tries the built-in engine."));

        doc.Blocks.Add(H(ru ? "ffmpeg" : "ffmpeg"));
        doc.Blocks.Add(P(ru
            ? "ffmpeg нужен, чтобы склеить видео и звук в один .mp4. Юрудо кладёт его в папку tools рядом с программой или в %LocalAppData%\\Yurudo\\tools."
            : "ffmpeg muxes video and audio into one .mp4. Yurudo stores it in tools next to the app or in %LocalAppData%\\Yurudo\\tools."));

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

        doc.Blocks.Add(H(ru ? "Cookies для YouTube" : "YouTube cookies"));
        doc.Blocks.Add(P(ru
            ? "Расширение Chrome для окна Юрудо не нужно. Обычные открытые ролики программа качает без входа и не отдаёт cookies в yt-dlp. Если ролик без аккаунта не открывается (возраст, закрытый доступ, «только для участников»), Юрудо сама берёт cookies: сначала из Chrome или Edge, если вы там уже вошли в YouTube; иначе открывает встроенное окно входа и сохраняет cookies."
            : "The Chrome extension is not required for the Yurudo window. Public videos are downloaded without a login, and cookies are not sent to yt-dlp. If a video cannot be opened anonymously (age, private, members-only), Yurudo takes cookies itself: first from Chrome or Edge if you are already signed in there, otherwise it opens a built-in sign-in window and saves the cookies."));
        doc.Blocks.Add(P(ru
            ? "Можно заранее нажать «Вход в YouTube…» или указать готовый cookies.txt (Netscape) через «Обзор…». Для встроенного браузера нужен Microsoft Edge WebView2 Runtime (Evergreen), обычно уже установлен вместе с Edge. Для проверки «вы не бот» вход не используется."
            : "You can also use «Sign in (browser)…» in advance, or point to an existing Netscape cookies.txt via «Browse…». The built-in browser needs the Microsoft Edge WebView2 Runtime (Evergreen), commonly installed with Edge. Bot-check pages do not use the login."));
        doc.Blocks.Add(P(ru
            ? "Если Chrome или Edge открыты, база cookies иногда занята. Тогда Юрудо откроет окно входа. В настройках можно дополнительно включить объединение с профилем Chrome или Edge."
            : "If Chrome or Edge is open, the cookie database can be locked. Yurudo then opens the sign-in window. Settings can also merge cookies from the Chrome or Edge profile."));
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

        doc.Blocks.Add(H(ru ? "Обновление yt-dlp" : "yt-dlp updates"));
        doc.Blocks.Add(P(ru
            ? "При запуске и перед скачиванием Юрудо проверяет yt-dlp и при необходимости обновляет его. Если YouTube снова начнёт качаться после обновления yt-dlp, отдельно ничего делать не нужно."
            : "On startup and before a download, Yurudo checks yt-dlp and updates it when needed."));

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
