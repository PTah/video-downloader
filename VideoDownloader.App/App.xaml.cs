using System.Windows;
using VideoDownloader.App.Services.Diagnostics;

namespace VideoDownloader.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            AppSessionLog.Write("Session", $"Application.OnExit (exit code {e.ApplicationExitCode}).");
        }
        catch
        {
            // ignore
        }

        base.OnExit(e);
    }
}

