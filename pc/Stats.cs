using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabPanel;

/// <summary>Samples CPU/RAM/network/GPU/temperatures once per second and builds the /api/stats JSON.</summary>
sealed class Stats
{
    const int History = 300;  // 5 minutes at one sample per second
    readonly object _lock = new();
    double _cpu, _down, _up, _diskR, _diskW;
    double? _gpu;
    double[] _cores = Array.Empty<double>();  // per logical processor, %
    double[] _acpi = Array.Empty<double>();
    Dictionary<string, double> _temps = new();
    Dictionary<string, double> _extra = new();  // power, voltage, GPU memory (LibreHardwareMonitor only)
    (long rx, long tx)? _net0;                  // network counters at start, for "transferred" totals
    long _netRx, _netTx;
    readonly List<double> _cpuH = new(), _ramH = new(), _downH = new(), _upH = new(), _gpuH = new(),
        _drH = new(), _dwH = new(), _cpuTH = new(), _gpuTH = new();
    Process? _ps;
    bool _noNvidia;
    long _sequence;

    // ------------------------------------------------------------ native
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    static (ulong total, ulong used) Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        return (m.ullTotalPhys, m.ullTotalPhys - m.ullAvailPhys);
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, byte[] buf, int len, out int ret);

    /// <summary>Idle and busy times per logical processor (SystemProcessorPerformanceInformation, 48 bytes each).</summary>
    static (long idle, long total)[]? CoreTimes()
    {
        int n = Environment.ProcessorCount;
        var buf = new byte[n * 48];
        if (NtQuerySystemInformation(8, buf, buf.Length, out int ret) != 0 || ret != buf.Length) return null;
        var r = new (long, long)[n];
        for (int i = 0; i < n; i++)
        {
            long idle = BitConverter.ToInt64(buf, i * 48);
            long kern = BitConverter.ToInt64(buf, i * 48 + 8);   // kernel time includes idle
            long user = BitConverter.ToInt64(buf, i * 48 + 16);
            r[i] = (idle, kern + user);
        }
        return r;
    }

    static (ulong idle, ulong total) CpuTimes()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        return (idle, kernel + user);  // kernel time includes idle
    }

    static List<object> Disks()
    {
        var list = new List<object>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                list.Add(new Dictionary<string, object> { ["name"] = d.Name[..2], ["total"] = d.TotalSize, ["used"] = d.TotalSize - d.TotalFreeSpace });
            }
            catch { }
        }
        return list;
    }

    static (long rx, long tx)? NetBytes()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up ||
                    n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try { var s = n.GetIPv4Statistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
            }
            return (rx, tx);
        }
        catch { return null; }
    }

    // ------------------------------------------------------------ GPU / temperatures
    // GPU load comes from the Windows "GPU Engine" performance counters (any vendor, same source
    // as Task Manager), read by one long-lived PowerShell process.
    const string PsLoop = """
$ErrorActionPreference='SilentlyContinue'
while ($true) {
  $g=@{}
  foreach ($s in (Get-Counter '\GPU Engine(*)\Utilization Percentage').CounterSamples) {
    if ($s.InstanceName -match '(luid_\S+?_phys_\d+)_eng_(\d+)_engtype_(.+)$') { $g["$($matches[1])|$($matches[2])|$($matches[3])"] += $s.CookedValue }
  }
  $m=0; foreach ($v in $g.Values) { if ($v -gt $m) { $m=$v } }
  $t=@(); foreach ($z in (Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature)) { $t += [math]::Round($z.CurrentTemperature/10-273.15,1) }
  $dr=[long]0; $dw=[long]0
  $d=Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'"
  if ($d) { $dr=[long]$d.DiskReadBytesPerSec; $dw=[long]$d.DiskWriteBytesPerSec }
  '{"gpu":' + [math]::Round($m,1).ToString([cultureinfo]::InvariantCulture) + ',"dr":' + $dr + ',"dw":' + $dw + ',"acpi":[' + (($t | ForEach-Object { $_.ToString([cultureinfo]::InvariantCulture) }) -join ',') + ']}'
  Start-Sleep -Seconds 1
}
""";

    void GpuReader()
    {
        while (true)
        {
            try
            {
                var psi = new ProcessStartInfo("powershell.exe")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-Command");
                psi.ArgumentList.Add(PsLoop);
                _ps = Process.Start(psi);
                if (_ps != null)
                {
                    _ps.ErrorDataReceived += (_, _) => { };
                    _ps.BeginErrorReadLine();
                    string? line;
                    while ((line = _ps.StandardOutput.ReadLine()) != null)
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(line);
                            double g = doc.RootElement.GetProperty("gpu").GetDouble();
                            var acpi = new List<double>();
                            if (doc.RootElement.TryGetProperty("acpi", out var a))
                                foreach (var x in a.EnumerateArray()) acpi.Add(x.GetDouble());
                            double dr = doc.RootElement.TryGetProperty("dr", out var drE) ? drE.GetDouble() : 0;
                            double dw = doc.RootElement.TryGetProperty("dw", out var dwE) ? dwE.GetDouble() : 0;
                            lock (_lock) { _gpu = Math.Min(100.0, g); _acpi = acpi.ToArray(); _diskR = dr; _diskW = dw; }
                        }
                        catch { }
                    }
                    _ps.WaitForExit();
                }
            }
            catch { }
            Thread.Sleep(10000);  // PowerShell died: retry later
        }
    }

    public void Shutdown()
    {
        try { _ps?.Kill(true); } catch { }
    }

    double? Nvidia()
    {
        if (_noNvidia) return null;
        try
        {
            var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=temperature.gpu --format=csv,noheader,nounits")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } return null; }
            return double.Parse(p.StandardOutput.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], CultureInfo.InvariantCulture);
        }
        catch (System.ComponentModel.Win32Exception) { _noNvidia = true; return null; }  // no NVIDIA driver
        catch { return null; }
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>CPU/GPU temps from the LibreHardwareMonitor web server (port 8085), if it is running.</summary>
    static readonly string[] LhmCategories =
        { "Temperatures", "Powers", "Voltages", "Load", "Clocks", "Fans", "Data", "Throughput", "Controls", "Levels", "Factors", "Currents" };

    /// <summary>Sensors from the LibreHardwareMonitor web server (port 8085), if it is running.
    /// Keys: CPU, GPU (temperatures, °C) and pow_cpu, pow_gpu (W), volt_cpu (V), mem_gpu (%), hot_gpu (°C).</summary>
    static Dictionary<string, double> Lhm()
    {
        var found = new Dictionary<string, double>();
        try
        {
            using var doc = JsonDocument.Parse(Http.GetStringAsync("http://127.0.0.1:8085/data.json").GetAwaiter().GetResult());
            void Walk(JsonElement n, string hw, string cat)
            {
                string txt = n.TryGetProperty("Text", out var t) ? t.GetString() ?? "" : "";
                string val = n.TryGetProperty("Value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool hasChildren = n.TryGetProperty("Children", out var ch) && ch.ValueKind == JsonValueKind.Array;

                if (Array.IndexOf(LhmCategories, txt) >= 0) cat = txt;
                else if (hasChildren && cat == "")
                {
                    // a hardware node: tell CPU from GPU by its icon (cpu.png, nvidia.png, ati.png...) or its name
                    string img = n.TryGetProperty("ImageURL", out var im) ? im.GetString() ?? "" : "";
                    string icon = Path.GetFileNameWithoutExtension(img).ToLowerInvariant();
                    if (icon == "cpu") hw = "cpu";
                    else if (icon is "nvidia" or "ati" or "amd" or "intelgpu" or "gpu") hw = "gpu";
                    else if (Regex.IsMatch(txt, @"Radeon|GeForce|NVIDIA|RTX|GTX|Arc\b|Graphics", RegexOptions.IgnoreCase)) hw = "gpu";
                    else if (Regex.IsMatch(txt, @"Ryzen|Xeon|Core\s*(i\d|Ultra)|Processor|i[3579]-\d", RegexOptions.IgnoreCase)) hw = "cpu";
                }

                if (val.Length > 0)
                {
                    var m = Regex.Match(val.Trim(), @"^[\d.,]+");
                    if (m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    {
                        if (val.Contains("°C"))
                        {
                            if (Regex.IsMatch(txt, @"^(CPU Package|Core \(Tctl/Tdie\)|Core Max|CPU Total)$")) found.TryAdd("CPU", d);
                            else if (txt is "GPU Core" or "GPU Hot Spot") found.TryAdd("GPU", d);
                            if (txt == "GPU Hot Spot") found.TryAdd("hot_gpu", d);
                        }
                        else if (cat == "Powers")
                        {
                            if (hw == "cpu" && Regex.IsMatch(txt, @"Package|Total", RegexOptions.IgnoreCase)) found.TryAdd("pow_cpu", d);
                            else if (hw == "gpu" && Regex.IsMatch(txt, @"^GPU (Package|Power|Core|Total)", RegexOptions.IgnoreCase)) found.TryAdd("pow_gpu", d);
                        }
                        else if (cat == "Voltages" && hw == "cpu" && Regex.IsMatch(txt, @"Core|Vcore|CPU", RegexOptions.IgnoreCase)) found.TryAdd("volt_cpu", d);
                        else if (cat == "Load" && hw == "gpu" && txt == "GPU Memory") found.TryAdd("mem_gpu", d);
                    }
                }
                if (hasChildren)
                    foreach (var c in ch.EnumerateArray()) Walk(c, hw, cat);
            }
            Walk(doc.RootElement, "", "");
        }
        catch { }
        return found;
    }

    Dictionary<string, double> Temperatures(double[] acpi)
    {
        var t = Lhm();
        if (!t.ContainsKey("GPU") && Nvidia() is double n) t["GPU"] = n;
        if (!t.ContainsKey("CPU") && acpi.Length > 0) t["CPU"] = acpi.Max();
        return t;
    }

    // ------------------------------------------------------------ sampler
    public void Start()
    {
        new Thread(GpuReader) { IsBackground = true }.Start();
        new Thread(Sampler) { IsBackground = true }.Start();
    }

    static void Push(List<double> h, double v)
    {
        h.Add(Math.Round(v, 1));
        if (h.Count > History) h.RemoveRange(0, h.Count - History);
    }

    void Sampler()
    {
        var (prevIdle, prevTotal) = CpuTimes();
        var prevNet = NetBytes();
        var prevCores = CoreTimes();
        var sw = Stopwatch.StartNew();
        double prevNetT = 0, lastTemp = -100;
        while (true)
        {
            Thread.Sleep(1000);
            var (idle, total) = CpuTimes();
            double dTotal = total - prevTotal;
            double cpu = dTotal > 0 ? 100.0 * (1 - (idle - prevIdle) / dTotal) : 0.0;
            prevIdle = idle; prevTotal = total;
            var (memTotal, memUsed) = Memory();
            var curCores = CoreTimes();
            double[] cores = Array.Empty<double>();
            if (curCores != null && prevCores != null && curCores.Length == prevCores.Length)
            {
                cores = new double[curCores.Length];
                for (int i = 0; i < cores.Length; i++)
                {
                    double dt = curCores[i].total - prevCores[i].total;
                    cores[i] = dt > 0 ? Math.Round(Math.Clamp(100.0 * (1 - (curCores[i].idle - prevCores[i].idle) / dt), 0, 100), 1) : 0;
                }
            }
            prevCores = curCores;
            double? down = null, up = null;
            double now = sw.Elapsed.TotalSeconds;
            if (now - prevNetT >= 2)
            {
                var cur = NetBytes();
                if (cur != null && prevNet != null)
                {
                    double dt = now - prevNetT;
                    down = Math.Max(0, cur.Value.rx - prevNet.Value.rx) / dt;
                    up = Math.Max(0, cur.Value.tx - prevNet.Value.tx) / dt;
                }
                if (cur != null)
                {
                    _net0 ??= cur;
                    _netRx = Math.Max(0, cur.Value.rx - _net0.Value.rx);
                    _netTx = Math.Max(0, cur.Value.tx - _net0.Value.tx);
                }
                prevNet = cur; prevNetT = now;
            }
            if (now - lastTemp >= 5)  // temperature sources can be slow
            {
                lastTemp = now;
                double[] acpi;
                lock (_lock) acpi = _acpi;
                var all = Temperatures(acpi);
                var temps = new Dictionary<string, double>();
                var extra = new Dictionary<string, double>();
                foreach (var kv in all) (kv.Key is "CPU" or "GPU" ? temps : extra)[kv.Key] = kv.Value;
                lock (_lock) { _temps = temps; _extra = extra; }
            }
            lock (_lock)
            {
                _cpu = Math.Round(Math.Clamp(cpu, 0, 100), 1);
                _cores = cores;
                if (down != null) { _down = down.Value; _up = up!.Value; }
                Push(_cpuH, cpu);
                Push(_ramH, memTotal > 0 ? 100.0 * memUsed / memTotal : 0);
                Push(_downH, _down);
                Push(_upH, _up);
                Push(_gpuH, _gpu ?? 0.0);
                Push(_drH, _diskR);
                Push(_dwH, _diskW);
                Push(_cpuTH, _temps.TryGetValue("CPU", out var ct) ? ct : 0);
                Push(_gpuTH, _temps.TryGetValue("GPU", out var gt) ? gt : 0);
                _sequence++;
            }
        }
    }

    public string SnapshotJson(long? since = null)
    {
        var (memTotal, memUsed) = Memory();
        var d = new Dictionary<string, object?>();
        lock (_lock)
        {
            // All history series are sampled together and have the same bounded length.
            // Send a full window on first request, after a missed window, or after a server restart.
            long historyStart = _sequence - _cpuH.Count;
            bool fullHistory = !since.HasValue || since.Value < historyStart || since.Value > _sequence;
            int offset = fullHistory ? 0 : (int)(since!.Value - historyStart);
            d["sequence"] = _sequence;
            d["history_start"] = historyStart + offset;
            d["history_full"] = fullHistory;
            d["cpu"] = _cpu; d["down"] = _down; d["up"] = _up; d["gpu"] = _gpu;
            d["temps"] = new Dictionary<string, double>(_temps);
            d["cpu_hist"] = _cpuH.Skip(offset).ToArray(); d["ram_hist"] = _ramH.Skip(offset).ToArray();
            d["down_hist"] = _downH.Skip(offset).ToArray(); d["up_hist"] = _upH.Skip(offset).ToArray(); d["gpu_hist"] = _gpuH.Skip(offset).ToArray();
            d["cores"] = _cores;
            d["disk_r"] = _diskR; d["disk_w"] = _diskW;
            d["disk_r_hist"] = _drH.Skip(offset).ToArray(); d["disk_w_hist"] = _dwH.Skip(offset).ToArray();
            d["cpu_temp_hist"] = _cpuTH.Skip(offset).ToArray(); d["gpu_temp_hist"] = _gpuTH.Skip(offset).ToArray();
            d["extra"] = new Dictionary<string, double>(_extra);
            d["net_rx_total"] = _netRx; d["net_tx_total"] = _netTx;
        }
        d["host"] = Environment.MachineName;
        d["uptime"] = Environment.TickCount64 / 1000;
        d["ram_total"] = memTotal; d["ram_used"] = memUsed;
        d["disks"] = Disks();
        d["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return JsonSerializer.Serialize(d);
    }
}
