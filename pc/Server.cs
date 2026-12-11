using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace TabPanel;

/// <summary>Minimal HTTP/1.1 server (keep-alive) on a raw TcpListener: no URL reservation or admin rights needed.</summary>
sealed class HttpServer
{
    readonly int _port;
    TcpListener? _listener;
    readonly Dictionary<string, byte[]> _pages = new();
    readonly HttpRoutes _routes;

    public HttpServer(int port, Stats stats)
    {
        _port = port;
        _routes = new HttpRoutes(port, stats, _pages);
    }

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
        _pages["/impostazioni"] = Resource("settings.html");
        _pages["/info"] = Resource("info.html");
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

    internal static string Reason(int code) => code switch
    {
        200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden",
        404 => "Not Found", 413 => "Payload Too Large", 429 => "Too Many Requests", _ => "Error",
    };

    internal static void Send(Stream s, int code, byte[] body, string ctype, bool close, string cache = "no-store")
    {
        var head = $"HTTP/1.1 {code} {Reason(code)}\r\nContent-Type: {ctype}\r\nContent-Length: {body.Length}\r\n" +
                   $"Cache-Control: {cache}\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n";
        var hb = Encoding.ASCII.GetBytes(head);
        var all = new byte[hb.Length + body.Length];
        hb.CopyTo(all, 0);
        body.CopyTo(all, hb.Length);
        s.Write(all, 0, all.Length);
    }

    internal static void SendJson(Stream s, int code, object obj, bool close = false) =>
        Send(s, code, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(obj), "application/json", close);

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
                    if (!_routes.Route(ns, method, path, query, body, headers, local, ref close)) break;
                    if (close) break;
                }
            }
        }
        catch { }
    }
}
