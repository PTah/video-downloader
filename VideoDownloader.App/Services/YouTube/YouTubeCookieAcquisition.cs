using System.IO;
using System.Net;
using VideoDownloader.App.Services.Settings;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Takes YouTube login cookies from the local Chrome/Edge profile when a video needs an account.
/// The Chrome extension is not required.
/// </summary>
public static class YouTubeCookieAcquisition
{
    public static string DefaultCookiePath =>
        Path.Combine(UserSettingsStore.GetAppDataDirectory(), "youtube_cookies_auto.txt");

    public static string? TryExportBrowserLoginCookies(Action<string>? log, bool russianUi)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        foreach (var kind in new[] { ChromiumBrowserProfileKind.Chrome, ChromiumBrowserProfileKind.Edge })
        {
            var jar = new CookieContainer();
            var result = ChromiumWindowsProfileCookieImporter.TryMergeInto(jar, kind);
            if (result.CookiesAdded <= 0)
            {
                log?.Invoke(russianUi
                    ? $"Cookies из {kind}: {result.ErrorMessage ?? "нет входа"}"
                    : $"{kind} cookies: {result.ErrorMessage ?? "no login"}");
                continue;
            }

            var dest = DefaultCookiePath;
            NetscapeCookieFile.WriteFromContainer(dest, jar);
            if (!NetscapeCookieFile.FileHasLoginCookies(dest))
            {
                log?.Invoke(russianUi
                    ? $"В {kind} нет входа в YouTube."
                    : $"{kind} has no YouTube login cookies.");
                continue;
            }

            log?.Invoke(russianUi
                ? $"Взяла cookies входа YouTube из {kind}."
                : $"Took YouTube login cookies from {kind}.");
            PersistCookiePath(dest);
            return dest;
        }

        return null;
    }

    public static void PersistCookiePath(string path)
    {
        try
        {
            var settings = UserSettingsStore.Load();
            settings.YouTubeCookiesFilePath = path;
            UserSettingsStore.Save(settings);
        }
        catch
        {
            // Download can still use the path for this session.
        }
    }
}
