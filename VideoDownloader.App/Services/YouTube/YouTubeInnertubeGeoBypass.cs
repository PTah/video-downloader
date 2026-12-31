using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VideoDownloader.App.Services.YouTube;

/// <summary>
/// yt-dlp-style geo bypass: duplicate Innertube <c>context.client</c> entries with varying <c>gl</c> (and default <c>hl</c>)
/// so YouTube may return playable streams when the default region is blocked or restricted.
/// </summary>
public static class YouTubeInnertubeGeoBypass
{
    /// <summary>Default region codes to try when geo bypass is enabled (comma-separated list can override in settings).</summary>
    public const string DefaultCountriesCsv =
        "US,GB,DE,FR,JP,KR,CA,AU,NL,PL,IN,BR,IT,ES,MX,SE,NO,TR,ID";

    /// <summary>
    /// Builds the effective player profile list: either the base list unchanged, or expanded with <c>gl</c> permutations.
    /// </summary>
    public static List<Dictionary<string, object?>> BuildEffectiveClientProfiles(
        IReadOnlyList<Dictionary<string, object?>> baseProfiles,
        bool geoBypassEnabled,
        string? countriesCsv)
    {
        if (!geoBypassEnabled)
        {
            return baseProfiles.Select(CloneProfile).ToList();
        }

        var countries = ParseCountryCodes(countriesCsv);
        if (countries.Count == 0)
        {
            countries = ParseCountryCodes(DefaultCountriesCsv);
        }

        var result = new List<Dictionary<string, object?>>(baseProfiles.Count * Math.Max(1, countries.Count));
        foreach (var p in baseProfiles)
        {
            if (!ShouldExpandWithGl(p))
            {
                result.Add(CloneProfile(p));
                continue;
            }

            foreach (var gl in countries)
            {
                var c = CloneProfile(p);
                c["gl"] = gl;
                if (!c.ContainsKey("hl"))
                {
                    c["hl"] = "en";
                }

                result.Add(c);
            }
        }

        return result;
    }

    /// <summary>Heuristic: Innertube message suggests geographic / availability restriction.</summary>
    public static bool LooksLikeGeoOrRegionBlock(string? playabilityReasonOrMessage)
    {
        if (string.IsNullOrWhiteSpace(playabilityReasonOrMessage))
        {
            return false;
        }

        var s = playabilityReasonOrMessage.ToUpperInvariant();
        if (s.Contains("UNAVAILABLE", StringComparison.Ordinal) &&
            (s.Contains("COUNTRY", StringComparison.Ordinal) || s.Contains("REGION", StringComparison.Ordinal)))
        {
            return true;
        }

        if (Regex.IsMatch(playabilityReasonOrMessage, @"not available in your country", RegexOptions.IgnoreCase))
        {
            return true;
        }

        if (s.Contains("GEO", StringComparison.Ordinal) && s.Contains("BLOCK", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static bool ShouldExpandWithGl(Dictionary<string, object?> profile)
    {
        if (!profile.TryGetValue("clientName", out var n) || n is not string name)
        {
            return false;
        }

        // Clients that accept gl in Innertube context (aligned with common yt-dlp usage).
        return name switch
        {
            "WEB" or "MWEB" or "WEB_EMBEDDED_PLAYER" or "ANDROID" or "IOS" => true,
            _ => false
        };
    }

    private static List<string> ParseCountryCodes(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return new List<string>();
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var code = part.Trim().ToUpperInvariant();
            if (code.Length == 2 && char.IsLetter(code[0]) && char.IsLetter(code[1]))
            {
                set.Add(code);
            }
        }

        return set.OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    private static Dictionary<string, object?> CloneProfile(Dictionary<string, object?> p)
    {
        return new Dictionary<string, object?>(p, StringComparer.Ordinal);
    }
}
