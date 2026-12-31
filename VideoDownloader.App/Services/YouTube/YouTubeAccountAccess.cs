using System;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// Distinguishes videos that need a signed-in account from YouTube bot-check / IP blocks.
/// Cookies must not be sent just because YouTube asked to "confirm you're not a bot".
/// </summary>
public static class YouTubeAccountAccess
{
    public static bool LooksLikeBotCheck(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return Contains(text, "not a bot") ||
               Contains(text, "confirm you're not a bot") ||
               Contains(text, "confirm you’re not a bot");
    }

    public static bool LooksLikeAccountRequired(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || LooksLikeBotCheck(text))
        {
            return false;
        }

        return Contains(text, "age-restricted") ||
               Contains(text, "age restricted") ||
               Contains(text, "confirm your age") ||
               Contains(text, "inappropriate for some users") ||
               Contains(text, "members-only") ||
               Contains(text, "members only") ||
               Contains(text, "Join this channel") ||
               Contains(text, "channel's members") ||
               Contains(text, "channel’s members") ||
               Contains(text, "Private video") ||
               Contains(text, "This video is private") ||
               Contains(text, "LOGIN_REQUIRED") ||
               Contains(text, "Please sign in") ||
               Contains(text, "Sign in if you've been granted access") ||
               Contains(text, "Sign in if you’ve been granted access") ||
               Contains(text, "only available to Music Premium") ||
               Contains(text, "This video is available to this channel's members");
    }

    public static bool HasCookiesFile(string? cookiesFilePath) =>
        !string.IsNullOrWhiteSpace(cookiesFilePath) && System.IO.File.Exists(cookiesFilePath);

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);
}
