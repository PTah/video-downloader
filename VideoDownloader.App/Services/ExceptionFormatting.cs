namespace VideoDownloader.App.Services;

/// <summary>
/// Formats exception chains for logs (SSL errors often hide detail in InnerException).
/// </summary>
public static class ExceptionFormatting
{
    public static string FormatChain(Exception ex)
    {
        if (ex is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
        {
            var m = e.Message?.Trim();
            if (!string.IsNullOrEmpty(m))
            {
                parts.Add(m);
            }
        }

        return parts.Count == 0 ? ex.ToString() : string.Join(" | ", parts);
    }
}
