using System.Text;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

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
        Dictionary<string, string> headers, bool local, string remoteAddress, ref bool close)
    {
        if (method == "GET" || method == "HEAD")
        {
            if (path == "/api/games" || path == "/api/cover")
            {
                if (!Remote.TokenValid(HttpRequestParsing.TokenOf(headers, true), HttpRequestParsing.DeviceIdOf(headers))) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
                if (path == "/api/games")
                {
                    var list = Games.All().Select(g => new
                    {
                        id = g.Id,
                        name = g.Name,
                        src = g.Src,
                        store = g.Src switch
                        {
                            "steam" => "Steam",
                            "epic" => "Epic Games",
                            "ea" => "EA app",
                            "gog" => "GOG",
                            _ => g.Src
                        },
                        art = g.Art,
                        artAvailable = g.Art != "none",
                        installPath = g.InstallPath ?? g.WorkDir,
                        status = (g.InstallPath ?? g.WorkDir) != null && Directory.Exists(g.InstallPath ?? g.WorkDir)
                            ? "Installato"
                            : "Disponibilità non verificata"
                    }).ToList();
                    HttpServer.SendJson(ns, 200, new { games = list }, close);
                    return true;
                }
                var game = Games.Find(HttpRequestParsing.QueryValue(query, "id"));
                var cover = game == null ? null : Games.Cover(game);
                if (cover == null) HttpServer.Send(ns, 404, Encoding.ASCII.GetBytes("no cover"), "text/plain", close);
                else HttpServer.Send(ns, 200, cover.Value.data, cover.Value.type, close, "private, max-age=3600");
                return true;
            }
            if (path == "/api/stats")
            {
                long? since = long.TryParse(HttpRequestParsing.QueryValue(query, "since"), out var requested) && requested >= 0
                    ? requested
                    : null;
                HttpServer.Send(ns, 200, Encoding.UTF8.GetBytes(_stats.SnapshotJson(since)), "application/json", close);
                return true;
            }
            if (path == "/api/info")
            {
                string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "Sconosciuta";
                HttpServer.SendJson(ns, 200, new { name = "TabPanel", version, developer = "feed-88", repository = "https://github.com/feed-88/TabPanel" }, close);
                return true;
            }
            if (_pages.TryGetValue(path, out var page)) { HttpServer.Send(ns, 200, page, "text/html; charset=utf-8", close); return true; }
            if (path == "/pin")
            {
                // Only reachable from this PC itself: shows the pairing PIN.
                if (!local)
                {
                    HttpServer.Send(ns, 403, Encoding.UTF8.GetBytes($"Apri questa pagina dal PC: http://localhost:{_port}/pin"), "text/plain; charset=utf-8", close);
                    return true;
                }
                string html = "<meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><body style='font:20px sans-serif;padding:32px;max-width:620px;margin:auto;background:#f5f7fa;color:#172033'>" +
                    "<h2>TabPanel - PIN di associazione</h2>" +
                    $"<p id='pin' style='font-size:64px;letter-spacing:12px;margin:10px 0;font-weight:700'>{Remote.GetPin()}</p>" +
                    "<p>Inseriscilo sul tablet nella schermata Controllo.</p>" +
                    $"<p style='color:#666'>Dispositivi associati: <b id='count'>{Remote.PairedCount()}</b></p>" +
                    "<button id='reset' style='padding:12px 18px;border:0;border-radius:8px;background:#c43d3d;color:white;font-size:16px;font-weight:700;cursor:pointer'>Rigenera PIN</button>" +
                    "<p id='status' style='color:#526174;font-size:15px'></p>" +
                    "<script>document.getElementById('reset').addEventListener('click',async function(){if(!confirm('Rigenerare il PIN? I dispositivi già associati resteranno collegati.'))return;var b=this,s=document.getElementById('status');b.disabled=true;s.textContent='Rigenerazione in corso…';try{var r=await fetch('/api/pin/reset',{method:'POST',headers:{'Content-Type':'application/json'},body:'{}'});var d=await r.json();if(!r.ok)throw new Error(d.error||'Operazione non riuscita');document.getElementById('pin').textContent=d.pin;document.getElementById('count').textContent=d.pairedCount;s.textContent='PIN aggiornato. I dispositivi già associati restano collegati.';}catch(e){s.textContent='Errore: '+e.message;}finally{b.disabled=false;}});</script>";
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

        if (!HttpRequestSecurity.IsAllowedPost(path, headers, _port))
        {
            HttpServer.SendJson(ns, 403, new { error = "forbidden origin or content type" }, close);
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

        if (path == "/api/pin/reset")
        {
            // PIN rotation is an administrative action and must only be available on the PC itself.
            if (!local) { HttpServer.SendJson(ns, 403, new { error = "local only" }, close); return true; }
            string pin = Remote.RegeneratePin();
            HttpServer.SendJson(ns, 200, new { pin, pairedCount = Remote.PairedCount() }, close);
        }
        else if (path == "/api/pair")
        {
            string pin = obj["pin"]?.ToString() ?? "";
            string deviceId = obj["deviceId"]?.ToString() ?? "";
            string status = Remote.Pair(pin, deviceId, remoteAddress, out var token);
            if (status == "ok") HttpServer.SendJson(ns, 200, new { token }, close);
            else if (status == "invalid-device") HttpServer.SendJson(ns, 400, new { error = status }, close);
            else HttpServer.SendJson(ns, status == "locked" ? 429 : 403, new { error = status }, close);
        }
        else if (path == "/api/launch")
        {
            if (!Remote.TokenValid(HttpRequestParsing.TokenOf(headers, false), HttpRequestParsing.DeviceIdOf(headers))) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
            var game = Games.Find(obj["id"]?.ToString() ?? "");
            if (game == null) HttpServer.SendJson(ns, 404, new { error = "unknown game" }, close);
            else if (!Games.Launch(game)) HttpServer.SendJson(ns, 429, new { error = "busy" }, close);
            else HttpServer.SendJson(ns, 200, new { ok = true, name = game.Name }, close);
        }
        else if (path == "/api/input")
        {
            headers.TryGetValue("X-Token", out var tk);
            if (!Remote.TokenValid(tk, HttpRequestParsing.DeviceIdOf(headers))) { HttpServer.SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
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

}
