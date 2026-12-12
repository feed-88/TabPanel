using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace TabPanel;

/// <summary>Minimal HTTP/1.1 server with bounded connections, requests and input sizes.</summary>
sealed class HttpServer
{
    const int MaxConcurrentClients = 64;
    const int MaxRequestsPerConnection = 100;
    const int MaxHeaderCount = 64;
    const int MaxHeaderBytes = 16 * 1024;
    const int MaxBodyBytes = 16 * 1024;
    const int ClientTimeoutMs = 15_000;

    readonly int _port;
    readonly SemaphoreSlim _clients = new(MaxConcurrentClients, MaxConcurrentClients);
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
        _listener.Start(64);
        new Thread(AcceptLoop) { IsBackground = true, Name = "TabPanel HTTP accept" }.Start();
    }

    void AcceptLoop()
    {
        while (true)
        {
            TcpClient? client = null;
            try
            {
                client = _listener!.AcceptTcpClient();
                if (!_clients.Wait(0))
                {
                    try
                    {
                        client.SendTimeout = 1000;
                        SendJson(client.GetStream(), 503, new { error = "server busy" }, true);
                    }
                    catch { }
                    client.Dispose();
                    continue;
                }

                var accepted = client;
                if (!ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { Handle(accepted); }
                    finally { _clients.Release(); }
                }))
                {
                    accepted.Dispose();
                    _clients.Release();
                }
            }
            catch
            {
                client?.Dispose();
                Thread.Sleep(100);
            }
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
        404 => "Not Found", 413 => "Payload Too Large", 429 => "Too Many Requests",
        503 => "Service Unavailable", _ => "Error",
    };

    internal static void Send(Stream s, int code, byte[] body, string ctype, bool close, string cache = "no-store")
    {
        var head = $"HTTP/1.1 {code} {Reason(code)}\r\nContent-Type: {ctype}\r\nContent-Length: {body.Length}\r\n" +
                   $"Cache-Control: {cache}\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n" +
                   $"X-Frame-Options: DENY\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n";
        var hb = Encoding.ASCII.GetBytes(head);
        var all = new byte[hb.Length + body.Length];
        hb.CopyTo(all, 0);
        body.CopyTo(all, hb.Length);
        s.Write(all, 0, all.Length);
    }

    internal static void SendJson(Stream s, int code, object obj, bool close = false) =>
        Send(s, code, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(obj), "application/json; charset=utf-8", close);

    void BadRequest(Stream stream)
    {
        try { SendJson(stream, 400, new { error = "bad request" }, true); } catch { }
    }

    void Handle(TcpClient c)
    {
        try
        {
            using (c)
            {
                c.NoDelay = true;
                c.ReceiveTimeout = ClientTimeoutMs;
                c.SendTimeout = 10_000;
                bool local = c.Client.RemoteEndPoint is IPEndPoint ep && IPAddress.IsLoopback(ep.Address);
                string remoteAddress = c.Client.RemoteEndPoint is IPEndPoint remote ? remote.Address.ToString() : "unknown";
                var ns = c.GetStream();
                var rs = new BufferedStream(ns, 8192);

                for (int requestNumber = 0; requestNumber < MaxRequestsPerConnection; requestNumber++)
                {
                    string? reqLine = ReadLine(rs);
                    if (reqLine == null) break;
                    if (!HttpRequestParsing.TryParseRequestLine(reqLine, out var method, out var target, out var version))
                    {
                        BadRequest(ns);
                        break;
                    }

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int headerBytes = 0;
                    bool headerEnd = false;
                    for (int i = 0; i < MaxHeaderCount; i++)
                    {
                        string? h = ReadLine(rs);
                        if (h == null) break;
                        headerBytes += Encoding.UTF8.GetByteCount(h) + 2;
                        if (headerBytes > MaxHeaderBytes)
                        {
                            SendJson(ns, 413, new { error = "headers too large" }, true);
                            return;
                        }
                        if (h.Length == 0) { headerEnd = true; break; }
                        if (!HttpRequestParsing.TryParseHeader(h, headers))
                        {
                            BadRequest(ns);
                            return;
                        }
                    }
                    if (!headerEnd)
                    {
                        BadRequest(ns);
                        break;
                    }

                    if (!HttpRequestParsing.TryGetContentLength(headers, MaxBodyBytes, out int bodyLength))
                    {
                        SendJson(ns, 400, new { error = "invalid content length or transfer encoding" }, true);
                        break;
                    }

                    var body = new byte[bodyLength];
                    for (int got = 0; got < bodyLength;)
                    {
                        int read = rs.Read(body, got, bodyLength - got);
                        if (read <= 0) throw new IOException("incomplete request body");
                        got += read;
                    }

                    string path = target.Split('?')[0];
                    int qi = target.IndexOf('?');
                    string query = qi >= 0 ? target[(qi + 1)..] : "";
                    bool close = version == "HTTP/1.0";
                    if (headers.TryGetValue("Connection", out var conn))
                    {
                        var directives = conn.Split(',').Select(x => x.Trim());
                        if (directives.Any(x => x.Equals("close", StringComparison.OrdinalIgnoreCase))) close = true;
                        else if (directives.Any(x => x.Equals("keep-alive", StringComparison.OrdinalIgnoreCase))) close = false;
                    }

                    if (!_routes.Route(ns, method, path, query, body, headers, local, remoteAddress, ref close)) break;
                    if (close) break;
                }
            }
        }
        catch { }
    }
}
