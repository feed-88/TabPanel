using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TabPanel;

/// <summary>Maps HTTP requests to TabPanel pages and application APIs.</summary>
sealed class HttpRoutes
{
    readonly int _port;
    readonly Stats _stats;
    readonly Dictionary<string, byte[]> _pages;

    public HttpRoutes(int port, Stats stats, Dictionary<string, byte[]> pages)
    {
        _port = port;
        _stats = stats;
        _pages = pages;
    }

    /// <summary>Returns false if the connection must be closed.</summary>
    public bool Route(Stream ns, string method, string path, string query, byte[] body,
        Dictionary<string, string> headers, bool local, ref bool close)
    {
        if (method == "GET" || method == "HEAD")
        {
            if (path == "/api/games" || path == "/api/cover")
            {
                if (!Remote.TokenValid(TokenOf(headers, true))) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
                if (path == "/api/games")
                {
                    var list = Games.All().Select(g => new { id = g.Id, name = g.Name, src = g.Src, art = g.Art }).ToList();
                    HttpServer.SendJson(ns, 200, new { games = list }, close);
                    return true;
                }
                var game = Games.Find(QueryValue(query, "id"));
                var cover = game == null ? null : Games.Cover(game);
                if (cover == null) HttpServer.Send(ns, 404, Encoding.ASCII.GetBytes("no cover"), "text/plain", close);
                else HttpServer.Send(ns, 200, cover.Value.data, cover.Value.type, close, "private, max-age=3600");
                return true;
            }
            if (path == "/api/stats") { HttpServer.Send(ns, 200, Encoding.UTF8.GetBytes(_stats.SnapshotJson()), "application/json", close); return true; }
            if (_pages.TryGetValue(path, out var page)) { HttpServer.Send(ns, 200, page, "text/html; charset=utf-8", close); return true; }
            if (path == "/pin")
            {
                // Only reachable from this PC itself: shows the pairing PIN.
                if (!local)
                {
                    HttpServer.Send(ns, 403, Encoding.UTF8.GetBytes($"Apri questa pagina dal PC: http://localhost:{_port}/pin"), "text/plain; charset=utf-8", close);
                    return true;
                }
                string html = "<meta charset=utf-8><body style='font:24px sans-serif;padding:40px'>" +
                    "<h2>TabPanel - PIN di associazione</h2>" +
                    $"<p style='font-size:64px;letter-spacing:12px;margin:10px 0'>{Remote.GetPin()}</p>" +
                    "<p>Inseriscilo sul tablet nella schermata Controllo.</p>" +
                    $"<p style='color:#666'>Dispositivi gi&agrave; associati: {Remote.PairedCount()}</p>";
                HttpServer.Send(ns, 200, Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", close);
                return true;
            }
            HttpServer.Send(ns, 404, Encoding.ASCII.GetBytes("not found"), "text/plain", close);
            return true;
        }

        if (method != "POST")
        {
            HttpServer.SendJson(ns, 404, new { error = "not found" }, close);
            return true;
        }

        JsonObject? obj;
        try { obj = JsonNode.Parse(body.Length == 0 ? "{}" : Encoding.UTF8.GetString(body)) as JsonObject; }
        catch (JsonException) { obj = null; }
        if (obj == null)
        {
            HttpServer.SendJson(ns, 400, new { error = "bad request" }, true);
            return false;
        }

        if (path == "/api/pair")
        {
            string pin = obj["pin"]?.ToString() ?? "";
            string status = Remote.Pair(pin, out var token);
            if (status == "ok") HttpServer.SendJson(ns, 200, new { token }, close);
            else HttpServer.SendJson(ns, status == "locked" ? 429 : 403, new { error = status }, close);
        }
        else if (path == "/api/launch")
        {
            if (!Remote.TokenValid(TokenOf(headers, false))) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
            var game = Games.Find(obj["id"]?.ToString() ?? "");
            if (game == null) HttpServer.SendJson(ns, 404, new { error = "unknown game" }, close);
            else if (!Games.Launch(game)) HttpServer.SendJson(ns, 429, new { error = "busy" }, close);
            else HttpServer.SendJson(ns, 200, new { ok = true, name = game.Name }, close);
        }
        else if (path == "/api/input")
        {
            headers.TryGetValue("X-Token", out var tk);
            if (!Remote.TokenValid(tk)) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
            if (obj["ops"] is not JsonArray ops || ops.Any(o => o is not JsonObject))
            {
                HttpServer.SendJson(ns, 400, new { error = "bad ops" }, close);
                return true;
            }
            HttpServer.SendJson(ns, 200, new { ok = true, n = Remote.RunOps(ops) }, close);
        }
        else HttpServer.SendJson(ns, 404, new { error = "not found" }, close);
        return true;
    }

    /// <summary>Pairing token from the X-Token header, or from the tp_token cookie (for images and read-only calls).</summary>
    static string? TokenOf(Dictionary<string, string> h, bool allowCookie)
    {
        if (h.TryGetValue("X-Token", out var t) && t.Length > 0) return t;
        if (allowCookie && h.TryGetValue("Cookie", out var c))
        {
            var m = Regex.Match(c, @"(?:^|;\s*)tp_token=([^;]*)");
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    static string QueryValue(string query, string key)
    {
        foreach (var kv in query.Split('&'))
        {
            int i = kv.IndexOf('=');
            if (i > 0 && kv[..i] == key) { try { return Uri.UnescapeDataString(kv[(i + 1)..]); } catch { return ""; } }
        }
        return "";
    }
}
