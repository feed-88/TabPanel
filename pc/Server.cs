using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TabPanel;

/// <summary>Minimal HTTP/1.1 server (keep-alive) on a raw TcpListener: no URL reservation or admin rights needed.</summary>
sealed class HttpServer
{
    readonly int _port;
    readonly Stats _stats;
    TcpListener? _listener;
    readonly Dictionary<string, byte[]> _pages = new();

    public HttpServer(int port, Stats stats) { _port = port; _stats = stats; }

    static byte[] Resource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                      ?? throw new FileNotFoundException(name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public void Start()
    {
        _pages["/"] = _pages["/index.html"] = Resource("panel.html");
        _pages["/control"] = Resource("control.html");
        _pages["/giochi"] = Resource("games.html");
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        new Thread(AcceptLoop) { IsBackground = true }.Start();
    }

    void AcceptLoop()
    {
        while (true)
        {
            try
            {
                var c = _listener!.AcceptTcpClient();
                ThreadPool.QueueUserWorkItem(_ => Handle(c));
            }
            catch { Thread.Sleep(100); }
        }
    }

    static string? ReadLine(Stream s)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int b = s.ReadByte();
            if (b < 0) return sb.Length == 0 ? null : sb.ToString();
            if (b == '\n') return sb.ToString();
            if (b != '\r')
            {
                sb.Append((char)b);
                if (sb.Length > 8192) throw new IOException("line too long");
            }
        }
    }

    static string Reason(int code) => code switch
    {
        200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden",
        404 => "Not Found", 413 => "Payload Too Large", 429 => "Too Many Requests", _ => "Error",
    };

    static void Send(Stream s, int code, byte[] body, string ctype, bool close, string cache = "no-store")
    {
        var head = $"HTTP/1.1 {code} {Reason(code)}\r\nContent-Type: {ctype}\r\nContent-Length: {body.Length}\r\n" +
                   $"Cache-Control: {cache}\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n";
        var hb = Encoding.ASCII.GetBytes(head);
        var all = new byte[hb.Length + body.Length];
        hb.CopyTo(all, 0);
        body.CopyTo(all, hb.Length);
        s.Write(all, 0, all.Length);
    }

    static void SendJson(Stream s, int code, object obj, bool close = false) =>
        Send(s, code, JsonSerializer.SerializeToUtf8Bytes(obj), "application/json", close);

    void Handle(TcpClient c)
    {
        try
        {
            using (c)
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 60000;
                c.SendTimeout = 10000;
                bool local = c.Client.RemoteEndPoint is IPEndPoint ep && IPAddress.IsLoopback(ep.Address);
                var ns = c.GetStream();
                var rs = new BufferedStream(ns, 8192);
                while (true)
                {
                    string? reqLine = ReadLine(rs);
                    if (reqLine == null) break;
                    if (reqLine.Length == 0) continue;
                    var parts = reqLine.Split(' ');
                    if (parts.Length < 2) break;
                    string method = parts[0], path = parts[1].Split('?')[0];
                    int qi = parts[1].IndexOf('?');
                    string query = qi >= 0 ? parts[1][(qi + 1)..] : "";

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < 100; i++)
                    {
                        string? h = ReadLine(rs);
                        if (string.IsNullOrEmpty(h)) break;
                        int idx = h.IndexOf(':');
                        if (idx > 0) headers[h[..idx].Trim()] = h[(idx + 1)..].Trim();
                    }

                    int n = 0;
                    if (headers.TryGetValue("Content-Length", out var cl)) int.TryParse(cl, out n);
                    if (n < 0 || n > 16384)
                    {
                        SendJson(ns, 413, new { error = "too large" }, true);
                        break;
                    }
                    var body = new byte[n];
                    for (int got = 0; got < n;)
                    {
                        int r = rs.Read(body, got, n - got);
                        if (r <= 0) throw new IOException("closed");
                        got += r;
                    }

                    bool close = headers.TryGetValue("Connection", out var conn) && conn.Equals("close", StringComparison.OrdinalIgnoreCase);
                    if (!Route(ns, method, path, query, body, headers, local, ref close)) break;
                    if (close) break;
                }
            }
        }
        catch { }
    }

    /// <summary>Returns false if the connection must be closed.</summary>
    /// <summary>Pairing token from the X-Token header, or from the tp_token cookie (for images and read-only calls).</summary>
    static string? TokenOf(Dictionary<string, string> h, bool allowCookie)
    {
        if (h.TryGetValue("X-Token", out var t) && t.Length > 0) return t;
        if (allowCookie && h.TryGetValue("Cookie", out var c))
        {
            var m = System.Text.RegularExpressions.Regex.Match(c, @"(?:^|;\s*)tp_token=([^;]*)");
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

    bool Route(Stream ns, string method, string path, string query, byte[] body, Dictionary<string, string> headers, bool local, ref bool close)
    {
        if (method == "GET" || method == "HEAD")
        {
            if (path == "/api/games" || path == "/api/cover")
            {
                if (!Remote.TokenValid(TokenOf(headers, true))) { SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
                if (path == "/api/games")
                {
                    var list = Games.All().Select(g => new { id = g.Id, name = g.Name, src = g.Src, art = g.Art }).ToList();
                    SendJson(ns, 200, new { games = list }, close);
                    return true;
                }
                var game = Games.Find(QueryValue(query, "id"));
                var cover = game == null ? null : Games.Cover(game);
                if (cover == null) Send(ns, 404, Encoding.ASCII.GetBytes("no cover"), "text/plain", close);
                else Send(ns, 200, cover.Value.data, cover.Value.type, close, "private, max-age=3600");
                return true;
            }
            if (path == "/api/stats") { Send(ns, 200, Encoding.UTF8.GetBytes(_stats.SnapshotJson()), "application/json", close); return true; }
            if (_pages.TryGetValue(path, out var page)) { Send(ns, 200, page, "text/html; charset=utf-8", close); return true; }
            if (path == "/pin")
            {
                // Only reachable from this PC itself: shows the pairing PIN.
                if (!local)
                {
                    Send(ns, 403, Encoding.UTF8.GetBytes($"Apri questa pagina dal PC: http://localhost:{_port}/pin"), "text/plain; charset=utf-8", close);
                    return true;
                }
                string html = "<meta charset=utf-8><body style='font:24px sans-serif;padding:40px'>" +
                    "<h2>TabPanel - PIN di associazione</h2>" +
                    $"<p style='font-size:64px;letter-spacing:12px;margin:10px 0'>{Remote.GetPin()}</p>" +
                    "<p>Inseriscilo sul tablet nella schermata Controllo.</p>" +
                    $"<p style='color:#666'>Dispositivi gi&agrave; associati: {Remote.PairedCount()}</p>";
                Send(ns, 200, Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", close);
                return true;
            }
            Send(ns, 404, Encoding.ASCII.GetBytes("not found"), "text/plain", close);
            return true;
        }

        if (method != "POST")
        {
            SendJson(ns, 404, new { error = "not found" }, close);
            return true;
        }

        JsonObject? obj;
        try { obj = JsonNode.Parse(body.Length == 0 ? "{}" : Encoding.UTF8.GetString(body)) as JsonObject; }
        catch (JsonException) { obj = null; }
        if (obj == null)
        {
            SendJson(ns, 400, new { error = "bad request" }, true);
            return false;
        }

        if (path == "/api/pair")
        {
            string pin = obj["pin"]?.ToString() ?? "";
            string status = Remote.Pair(pin, out var token);
            if (status == "ok") SendJson(ns, 200, new { token }, close);
            else SendJson(ns, status == "locked" ? 429 : 403, new { error = status }, close);
        }
        else if (path == "/api/launch")
        {
            if (!Remote.TokenValid(TokenOf(headers, false))) { SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
            var game = Games.Find(obj["id"]?.ToString() ?? "");
            if (game == null) SendJson(ns, 404, new { error = "unknown game" }, close);
            else if (!Games.Launch(game)) SendJson(ns, 429, new { error = "busy" }, close);
            else SendJson(ns, 200, new { ok = true, name = game.Name }, close);
        }
        else if (path == "/api/input")
        {
            headers.TryGetValue("X-Token", out var tk);
            if (!Remote.TokenValid(tk)) { SendJson(ns, 401, new { error = "unauthorized" }, close); return true; }
            if (obj["ops"] is not JsonArray ops || ops.Any(o => o is not JsonObject))
            {
                SendJson(ns, 400, new { error = "bad ops" }, close);
                return true;
            }
            SendJson(ns, 200, new { ok = true, n = Remote.RunOps(ops) }, close);
        }
        else SendJson(ns, 404, new { error = "not found" }, close);
        return true;
    }
}

/// <summary>Answers the tablet's UDP broadcast "TABPANEL?" with this PC's name and HTTP port.</summary>
static class Discovery
{
    public const int Port = 8766;

    public static void Start(int httpPort)
    {
        new Thread(() =>
        {
            Socket sock;
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                sock.Bind(new IPEndPoint(IPAddress.Any, Port));
            }
            catch { return; }  // port busy: discovery is optional
            var reply = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { app = "tabpanel", name = Environment.MachineName, port = httpPort }));
            var buf = new byte[256];
            while (true)
            {
                try
                {
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    int n = sock.ReceiveFrom(buf, ref from);
                    if (Encoding.UTF8.GetString(buf, 0, n).Trim() == "TABPANEL?") sock.SendTo(reply, from);
                }
                catch { Thread.Sleep(1000); }
            }
        }) { IsBackground = true }.Start();
    }
}
