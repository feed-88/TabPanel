using System.Text.RegularExpressions;

namespace TabPanel;

/// <summary>Pure helpers for extracting authentication tokens and URL query values.</summary>
internal static class HttpRequestParsing
{
    /// <summary>Pairing token from the X-Token header, or from the tp_token cookie when allowed.</summary>
    internal static string? TokenOf(Dictionary<string, string> headers, bool allowCookie)
    {
        if (headers.TryGetValue("X-Token", out var token) && token.Length > 0) return token;
        if (allowCookie && headers.TryGetValue("Cookie", out var cookie))
        {
            var match = Regex.Match(cookie, @"(?:^|;\s*)tp_token=([^;]*)");
            if (match.Success) return match.Groups[1].Value;
        }
        return null;
    }

    internal static string QueryValue(string query, string key)
    {
        foreach (var item in query.Split('&'))
        {
            int separator = item.IndexOf('=');
            if (separator > 0 && item[..separator] == key)
            {
                try { return Uri.UnescapeDataString(item[(separator + 1)..]); }
                catch { return ""; }
            }
        }
        return "";
    }
}
