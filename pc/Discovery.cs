using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace TabPanel;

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
