using System.Text.Json;

namespace VideoDownloader.App.Services.YouTube;

public static class YouTubeWatchPageParser
{
    public static string? TryExtractVisitorData(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        const string marker = "\"VISITOR_DATA\":\"";
        var idx = html.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0)
        {
            const string alt = "\"visitorData\":\"";
            idx = html.IndexOf(alt, StringComparison.Ordinal);
            if (idx < 0)
            {
                return null;
            }

            idx += alt.Length;
        }
        else
        {
            idx += marker.Length;
        }

        var end = html.IndexOf('"', idx);
        if (end <= idx)
        {
            return null;
        }

        var value = html.Substring(idx, end - idx);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public static bool TryExtractInitialPlayerJson(string html, out string json)
    {
        json = "";
        if (string.IsNullOrEmpty(html))
        {
            return false;
        }

        const string marker = "ytInitialPlayerResponse";
        var idx = html.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0)
        {
            return false;
        }

        var brace = html.IndexOf('{', idx);
        if (brace < 0)
        {
            return false;
        }

        var sliced = SliceBalancedObject(html, brace);
        if (string.IsNullOrEmpty(sliced))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(sliced);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        json = sliced;
        return true;
    }

    private static string? SliceBalancedObject(string s, int startIdx)
    {
        var depth = 0;
        var inStr = false;
        var esc = false;
        for (var i = startIdx; i < s.Length; i++)
        {
            var ch = s[i];
            if (inStr)
            {
                if (esc)
                {
                    esc = false;
                }
                else if (ch == '\\')
                {
                    esc = true;
                }
                else if (ch == '"')
                {
                    inStr = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inStr = true;
                continue;
            }

            if (ch == '{')
            {
                depth++;
            }
            else if (ch == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return s.Substring(startIdx, i - startIdx + 1);
                }
            }
        }

        return null;
    }
}
