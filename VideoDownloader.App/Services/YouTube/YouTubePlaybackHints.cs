namespace VideoDownloader.App.Services.YouTube;

/// <summary>End-user hints appended to Innertube / playback errors in logs and exceptions.</summary>
public static class YouTubePlaybackHints
{
    public static string AppendUserHints(string baseMessage, string? lastIssueLine)
    {
        var hint = HintForIssue(lastIssueLine);
        return string.IsNullOrEmpty(hint) ? baseMessage : baseMessage + hint;
    }

    private static string? HintForIssue(string? issue)
    {
        if (string.IsNullOrWhiteSpace(issue))
        {
            return null;
        }

        var u = issue.ToUpperInvariant();
        if (u.Contains("LOGIN") || u.Contains("SIGN IN TO") || u.Contains("SIGN_IN"))
        {
            return " Hint: sign in to YouTube in a browser, export cookies (Settings → Sign in), or enable Chrome/Edge profile import on Windows.";
        }

        if (u.Contains("AGE") || u.Contains("AGE-RESTRICTED") || u.Contains("CONTENT_CHECK"))
        {
            return " Hint: age-restricted videos need cookies from an account that can watch them.";
        }

        if (u.Contains("BOT") || u.Contains("BLOCK") || u.Contains("CONSENT"))
        {
            return " Hint: try cookies + HTTP proxy / VPN; geo bypass is enabled by default in Settings.";
        }

        if (u.Contains("PRIVATE") || u.Contains("UNAVAILABLE") || u.Contains("REMOVED"))
        {
            return null;
        }

        return null;
    }
}
