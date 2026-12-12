using System.Globalization;
using System.Text.RegularExpressions;

namespace TabPanel;

/// <summary>Pure helpers for validating HTTP request lines, headers and URL values.</summary>
internal static class HttpRequestParsing
{
    static readonly Regex MethodPattern = new(@"^[!#$%&'*+.^_`|~0-9A-Za-z-]+$", RegexOptions.CultureInvariant);
    static readonly Regex HeaderNamePattern = new(@"^[!#$%&'*+.^_`|~0-9A-Za-z-]+$", RegexOptions.CultureInvariant);

    internal static bool TryParseRequestLine(string line, out string method, out string target, out string version)
    {
        method = target = version = "";
        var parts = line.Split(' ');
        if (parts.Length != 3 || parts.Any(string.IsNullOrEmpty)) return false;
        if (!MethodPattern.IsMatch(parts[0])) return false;
        if (!parts[1].StartsWith('/') || parts[1].Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return false;
        if (parts[2] is not ("HTTP/1.0" or "HTTP/1.1")) return false;
        method = parts[0];
        target = parts[1];
        version = parts[2];
        return true;
    }

    internal static bool TryParseHeader(string line, Dictionary<string, string> headers)
    {
        int separator = line.IndexOf(':');
        if (separator <= 0) return false;
        string name = line[..separator];
        string value = line[(separator + 1)..].Trim();
        if (!HeaderNamePattern.IsMatch(name) || value.Any(c => (char.IsControl(c) && c != '\t'))) return false;

        if (headers.TryGetValue(name, out var existing))
        {
            // Duplicate framing headers are ambiguous and can enable request smuggling.
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                return false;
            headers[name] = existing + ", " + value;
        }
        else headers[name] = value;
        return true;
    }

    internal static bool TryGetContentLength(Dictionary<string, string> headers, int maximum, out int length)
    {
        length = 0;
        if (headers.ContainsKey("Transfer-Encoding")) return false;
        if (!headers.TryGetValue("Content-Length", out var raw)) return true;
        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out length)
            && length >= 0 && length <= maximum;
    }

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

    /// <summary>Device identifier associated with a pairing token, supplied as a cookie.</summary>
    internal static string? DeviceIdOf(Dictionary<string, string> headers)
    {
        if (headers.TryGetValue("X-Device-ID", out var id) && id.Length > 0) return id;
        if (!headers.TryGetValue("Cookie", out var cookie)) return null;
        var match = Regex.Match(cookie, @"(?:^|;\s*)tp_device_id=([^;]*)");
        return match.Success ? match.Groups[1].Value : null;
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
