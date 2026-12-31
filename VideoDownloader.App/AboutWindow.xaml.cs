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
            ? "\r\n\r\n\u0421\u0442\u0435\u043a \u0438 \u0438\u043d\u0441\u0442\u0440\u0443\u043c\u0435\u043d\u0442\u044b: .NET 8, C#, WPF. \u0421\u0435\u0442\u044c \u0438 \u0430\u043b\u0433\u043e\u0440\u0438\u0442\u043c\u044b \u0437\u0430\u0433\u0440\u0443\u0437\u043a\u0438 \u2014 \u0441\u043e\u0431\u0441\u0442\u0432\u0435\u043d\u043d\u044b\u0439 \u043a\u043e\u0434 (\u043d\u0430\u0442\u0438\u0432\u043d\u044b\u0439 HttpClient, Innertube, HLS/DASH). \u0421\u043a\u043b\u0435\u0439\u043a\u0430 \u0432 \u043e\u0434\u0438\u043d MP4: \u0432\u043d\u0435\u0448\u043d\u0438\u0439 ffmpeg (\u043d\u0430 PATH). \u0412\u0445\u043e\u0434 \u0432 YouTube \u0447\u0435\u0440\u0435\u0437 \u043e\u043a\u043d\u043e \u0431\u0440\u0430\u0443\u0437\u0435\u0440\u0430: WebView2 (\u043f\u0430\u043a\u0435\u0442 NuGet)."
            : "\r\n\r\nBuilt with: .NET 8, C#, WPF. Download logic: custom C# (HttpClient, YouTube Innertube, HLS/DASH). Single-file MP4 mux: external ffmpeg on PATH. YouTube sign-in dialog: WebView2 (NuGet).";

        AboutBodyTextBlock.Text = russianUi
            ? $"{product}\r\n\r\n\u0410\u0432\u0442\u043e\u0440: {author}\r\n\u0412\u0435\u0440\u0441\u0438\u044f: {versionLabel}{commitLine}{stack}\r\n\r\n(\u042f\u0437\u044b\u043a \u0438\u043d\u0442\u0435\u0440\u0444\u0435\u0439\u0441\u0430: \u0440\u0443\u0441\u0441\u043a\u0438\u0439)"
            : $"{product}\r\n\r\nAuthor: {author}\r\nVersion: {versionLabel}{commitLine}{stack}";
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}