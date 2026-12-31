using System.Reflection;
using System.Windows;

namespace VideoDownloader.App;

public partial class AboutWindow : Window
{
    public AboutWindow(bool russianUi)
    {
        InitializeComponent();
        Title = russianUi ? "\u041e \u043f\u0440\u043e\u0433\u0440\u0430\u043c\u043c\u0435" : "About";

        var asm = Assembly.GetExecutingAssembly();
        var rawInfo = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

        string versionLabel;
        string? commitDisplay = null;
        var plusIdx = rawInfo.IndexOf('+');
        if (plusIdx >= 0)
        {
            versionLabel = rawInfo[..plusIdx].Trim();
            var commit = rawInfo[(plusIdx + 1)..].Trim();
            if (commit.Length > 0)
            {
                // SDK often appends full git SHA after '+'; show a short prefix for readability.
                commitDisplay = commit.Length > 12 ? commit[..12] : commit;
            }
        }
        else if (!string.IsNullOrWhiteSpace(rawInfo))
        {
            versionLabel = rawInfo.Trim();
        }
        else
        {
            versionLabel = asm.GetName().Version?.ToString() ?? "?";
        }

        var product = asm.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Yurudo";
        var author = asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "Papa Tramp";

        var commitLine = commitDisplay is null
            ? string.Empty
            : (russianUi
                ? $"\r\n\u041a\u043e\u043c\u043c\u0438\u0442 \u0441\u0431\u043e\u0440\u043a\u0438 (git): {commitDisplay}"
                : $"\r\nBuild commit (git): {commitDisplay}");

        var stack = russianUi
            ? "\r\n\r\nСтек: .NET 8, C#, WPF. YouTube качается через yt-dlp; программа сама ставит yt-dlp, ffmpeg и Node.js. Расширение Chrome не требуется. Открытые ролики идут без входа; если ролик без аккаунта не открывается, Юрудо берёт cookies из Chrome/Edge или открывает окно входа WebView2."
            : "\r\n\r\nBuilt with: .NET 8, C#, WPF. YouTube downloads use yt-dlp; the app installs yt-dlp, ffmpeg, and Node.js. The Chrome extension is not required. Public videos download without a login; if a video needs an account, Yurudo takes cookies from Chrome/Edge or opens a WebView2 sign-in window.";

        AboutBodyTextBlock.Text = russianUi
            ? $"{product}\r\n\r\n\u0410\u0432\u0442\u043e\u0440: {author}\r\n\u0412\u0435\u0440\u0441\u0438\u044f: {versionLabel}{commitLine}{stack}\r\n\r\n(\u042f\u0437\u044b\u043a \u0438\u043d\u0442\u0435\u0440\u0444\u0435\u0439\u0441\u0430: \u0440\u0443\u0441\u0441\u043a\u0438\u0439)"
            : $"{product}\r\n\r\nAuthor: {author}\r\nVersion: {versionLabel}{commitLine}{stack}";
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}