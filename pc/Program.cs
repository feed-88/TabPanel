using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.Win32;

namespace TabPanel;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : 8765;

        using var mutex = new Mutex(true, @"Local\TabPanelAgent", out bool first);
        if (!first)
        {
            MessageBox.Show("TabPanel è già in esecuzione: cerca l'icona vicino all'orologio.", "TabPanel",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var stats = new Stats();
        var server = new HttpServer(port, stats);
        try { server.Start(); }
        catch (Exception e)
        {
            MessageBox.Show($"Impossibile usare la porta {port}: {e.Message}\nUn'altra copia di TabPanel (o il vecchio agente Python) è in esecuzione?",
                "TabPanel", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        stats.Start();
        Discovery.Start(port);

        var tray = new TrayContext(port);
        Application.ApplicationExit += (_, _) => stats.Shutdown();
        Application.Run(tray);
    }
}

sealed class TrayContext : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "TabPanel";

    readonly int _port;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _autostart;

    public TrayContext(int port)
    {
        _port = port;
        var ips = LanIps();
        string url = ips.Count > 0 ? $"http://{ips[0]}:{port}/" : $"http://localhost:{port}/";

        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("tabpanel.ico")!;
        _autostart = new ToolStripMenuItem("Avvia con Windows") { CheckOnClick = true, Checked = AutostartEnabled() };
        _autostart.Click += (_, _) => SetAutostart(_autostart.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Apri pannello nel browser", null, (_, _) => OpenPanel()));
        menu.Items.Add(new ToolStripMenuItem("Mostra PIN e indirizzi", null, (_, _) => ShowInfo()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autostart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Esci", null, (_, _) => Quit()));

        _icon = new NotifyIcon
        {
            Icon = new Icon(s),
            Text = "TabPanel - " + url.Replace("http://", ""),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowInfo(); };
        _icon.BalloonTipTitle = "TabPanel attivo";
        _icon.BalloonTipText = "Sul tablet apri " + url;
        _icon.ShowBalloonTip(4000);
    }

    static List<string> LanIps()
    {
        try
        {
            return Dns.GetHostEntry(Dns.GetHostName()).AddressList
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString()).Distinct().OrderBy(x => x).ToList();
        }
        catch { return new List<string>(); }
    }

    void OpenPanel()
    {
        try { Process.Start(new ProcessStartInfo($"http://localhost:{_port}/") { UseShellExecute = true }); } catch { }
    }

    void ShowInfo()
    {
        var ips = LanIps();
        string addr = ips.Count > 0 ? string.Join("\n", ips.Select(i => $"   http://{i}:{_port}/")) : $"   http://localhost:{_port}/";
        MessageBox.Show(
            $"Sul tablet (stessa rete Wi-Fi) apri:\n{addr}\n\nPIN per il controllo da tablet:  {Remote.GetPin()}\nDispositivi già associati: {Remote.PairedCount()}",
            "TabPanel", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static bool AutostartEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) != null;
    }

    static void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(RunName, "\"" + Environment.ProcessPath + "\"");
            else k.DeleteValue(RunName, false);
        }
        catch (Exception e)
        {
            MessageBox.Show("Impossibile modificare l'avvio automatico: " + e.Message, "TabPanel");
        }
    }

    void Quit()
    {
        _icon.Visible = false;
        _icon.Dispose();
        Application.Exit();
    }
}
