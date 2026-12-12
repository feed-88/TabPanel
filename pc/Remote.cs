using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TabPanel;

/// <summary>PIN pairing + mouse/keyboard injection (SendInput).
/// PIN and tokens live in %APPDATA%\TabPanel\config.json (same format as the old Python agent,
/// so tablets already paired keep working).</summary>
static class Remote
{
    static readonly string ConfigDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TabPanel");
    static readonly string ConfigFile = Path.Combine(ConfigDir, "config.json");
    const int MaxTokens = 20;
    static readonly object Lock = new();
    static readonly PairingAttemptLimiter PairingAttempts = new();

    // ------------------------------------------------------------ config
    static JsonObject Load()
    {
        JsonObject cfg;
        try { cfg = JsonNode.Parse(File.ReadAllText(ConfigFile)) as JsonObject ?? new JsonObject(); }
        catch { cfg = new JsonObject(); }
        bool changed = false;
        string pin = cfg["pin"]?.ToString() ?? "";
        if (!Regex.IsMatch(pin, @"^\d{6}$"))
        {
            cfg["pin"] = RandomNumberGenerator.GetInt32(1000000).ToString("D6");
            changed = true;
        }
        if (cfg["tokens"] is not JsonArray)
        {
            cfg["tokens"] = new JsonArray();
            changed = true;
        }
        if (cfg["devices"] is not JsonArray)
        {
            cfg["devices"] = new JsonArray();
            changed = true;
        }
        if (changed) Save(cfg);
        return cfg;
    }

    static void Save(JsonObject cfg)
    {
        Directory.CreateDirectory(ConfigDir);
        string tmp = ConfigFile + ".tmp";
        File.WriteAllText(tmp, cfg.ToJsonString());
        File.Move(tmp, ConfigFile, true);
    }

    public static string GetPin() { lock (Lock) return Load()["pin"]!.ToString(); }
    public static int PairedCount()
    {
        lock (Lock)
        {
            var cfg = Load();
            return ((JsonArray)cfg["tokens"]!).Count + ((JsonArray)cfg["devices"]!).Count;
        }
    }

    /// <summary>Creates a new pairing PIN and revokes every previously issued device token.</summary>
    public static string RegeneratePin()
    {
        lock (Lock)
        {
            var cfg = Load();
            string pin;
            do { pin = RandomNumberGenerator.GetInt32(1000000).ToString("D6"); }
            while (SameSecret(pin, cfg["pin"]!.ToString()));
            cfg["pin"] = pin;
            ((JsonArray)cfg["tokens"]!).Clear();
            ((JsonArray)cfg["devices"]!).Clear();
            Save(cfg);
            PairingAttempts.ClearAll();
            return pin;
        }
    }

    static bool SameSecret(string a, string b)
    {
        byte[] x = Encoding.UTF8.GetBytes(a), y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }

    /// <summary>"ok" (token issued) | "bad" | "locked" | "invalid-device"</summary>
    public static string Pair(string pin, string deviceId, string remoteAddress, out string? token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(deviceId) || !Regex.IsMatch(deviceId, @"^[A-Fa-f0-9-]{16,64}$"))
            return "invalid-device";
        string deviceKey = "device:" + deviceId;
        string addressKey = "address:" + remoteAddress;
        lock (Lock)
        {
            var now = DateTime.UtcNow;
            if (PairingAttempts.IsLocked(deviceKey, now) || PairingAttempts.IsLocked(addressKey, now))
                return "locked";
            var cfg = Load();
            if (!SameSecret(pin, cfg["pin"]!.ToString()))
            {
                PairingAttempts.RegisterFailure(deviceKey, now);
                PairingAttempts.RegisterFailure(addressKey, now);
                return "bad";
            }
            token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var devices = (JsonArray)cfg["devices"]!;
            for (int i = devices.Count - 1; i >= 0; i--)
            {
                if (string.Equals(devices[i]?["id"]?.ToString(), deviceId, StringComparison.OrdinalIgnoreCase))
                    devices.RemoveAt(i);
            }
            devices.Add(new JsonObject { ["id"] = deviceId, ["token"] = token });
            while (devices.Count > MaxTokens) devices.RemoveAt(0);
            PairingAttempts.Clear(deviceKey);
            PairingAttempts.Clear(addressKey);
            Save(cfg);
            return "ok";
        }
    }

    public static bool TokenValid(string? token, string? deviceId = null)
    {
        if (string.IsNullOrEmpty(token)) return false;
        lock (Lock)
        {
            var cfg = Load();
            foreach (var legacy in (JsonArray)cfg["tokens"]!)
                if (SameSecret(token, legacy?.ToString() ?? "")) return true;

            foreach (var device in (JsonArray)cfg["devices"]!)
            {
                string storedId = device?["id"]?.ToString() ?? "";
                string storedToken = device?["token"]?.ToString() ?? "";
                if (SameSecret(token, storedToken) &&
                    !string.IsNullOrEmpty(deviceId) &&
                    string.Equals(storedId, deviceId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }

    // ------------------------------------------------------------ SendInput
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nuint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nuint dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")]
    static extern short VkKeyScanW(char ch);

    const uint MOVE = 0x1, LDOWN = 0x2, LUP = 0x4, RDOWN = 0x8, RUP = 0x10, MDOWN = 0x20, MUP = 0x40, WHEEL = 0x800;
    const uint KEYUP = 0x2, EXTENDED = 0x1, UNICODE = 0x4;

    static readonly Dictionary<string, ushort> Keys = BuildKeys();
    static readonly Dictionary<string, ushort> Mods = new()
        { ["ctrl"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["win"] = 0x5B };
    static readonly HashSet<ushort> ExtKeys = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B };

    static Dictionary<string, ushort> BuildKeys()
    {
        var k = new Dictionary<string, ushort>
        {
            ["backspace"] = 0x08, ["tab"] = 0x09, ["enter"] = 0x0D, ["esc"] = 0x1B, ["space"] = 0x20,
            ["pgup"] = 0x21, ["pgdn"] = 0x22, ["end"] = 0x23, ["home"] = 0x24,
            ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["insert"] = 0x2D, ["delete"] = 0x2E, ["win"] = 0x5B, ["capslock"] = 0x14,
        };
        // media keys
        k["mute"] = 0xAD; k["voldown"] = 0xAE; k["volup"] = 0xAF;
        k["next"] = 0xB0; k["prev"] = 0xB1; k["stop"] = 0xB2; k["playpause"] = 0xB3;
        for (int i = 1; i <= 24; i++) k["f" + i] = (ushort)(0x6F + i);
        return k;
    }

    static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0)
    {
        var i = new INPUT { type = 0 };
        i.u.mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags };
        return i;
    }

    static INPUT Key(ushort vk = 0, uint flags = 0, ushort scan = 0)
    {
        var i = new INPUT { type = 1 };
        if (ExtKeys.Contains(vk)) flags |= EXTENDED;
        i.u.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags };
        return i;
    }

    static ushort? Vk(string name)
    {
        if (Keys.TryGetValue(name.ToLowerInvariant(), out var v)) return v;
        if (name.Length == 1)
        {
            short r = VkKeyScanW(name[0]);
            if (r != -1) return (ushort)(r & 0xFF);
        }
        return null;
    }

    static int Num(JsonNode? n, int lim)
    {
        try
        {
            double d = n is JsonValue v && v.TryGetValue<double>(out var dd) ? dd
                     : double.Parse(n?.ToString() ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            return (int)Math.Max(-lim, Math.Min(lim, Math.Truncate(d)));
        }
        catch { return 0; }
    }

    static string Str(JsonNode? n) { try { return n?.GetValue<string>() ?? ""; } catch { return n?.ToString() ?? ""; } }

    /// <summary>Executes the operations in order; returns how many events were injected.</summary>
    public static int RunOps(JsonArray ops)
    {
        var ev = new List<INPUT>();
        int count = 0;
        foreach (var node in ops)
        {
            if (++count > 200) break;
            if (node is not JsonObject op) continue;
            switch (Str(op["t"]))
            {
                case "move":
                    ev.Add(Mouse(MOVE, Num(op["dx"], 3000), Num(op["dy"], 3000)));
                    break;
                case "btn":
                {
                    string b = Str(op["b"]), a = Str(op["a"]);
                    (uint down, uint up) = b switch { "l" => (LDOWN, LUP), "r" => (RDOWN, RUP), "m" => (MDOWN, MUP), _ => (0u, 0u) };
                    if (down != 0 && (a == "down" || a == "click")) ev.Add(Mouse(down));
                    if (up != 0 && (a == "up" || a == "click")) ev.Add(Mouse(up));
                    break;
                }
                case "wheel":
                {
                    int d = Num(op["d"], 1200);
                    if (d != 0) ev.Add(Mouse(WHEEL, 0, 0, d));
                    break;
                }
                case "text":
                {
                    string s = Str(op["s"]);
                    if (s.Length > 200) s = s[..200];
                    foreach (char ch in s)
                    {
                        if (ch == '\r' || ch == '\n') { ev.Add(Key(Keys["enter"])); ev.Add(Key(Keys["enter"], KEYUP)); }
                        else if (ch == '\t') { ev.Add(Key(Keys["tab"])); ev.Add(Key(Keys["tab"], KEYUP)); }
                        else { ev.Add(Key(0, UNICODE, ch)); ev.Add(Key(0, UNICODE | KEYUP, ch)); }
                    }
                    break;
                }
                case "key":
                {
                    var vk = Vk(Str(op["k"]));
                    if (vk is null) break;
                    var mods = new List<ushort>();
                    if (op["mods"] is JsonArray ma)
                        foreach (var m in ma) if (Mods.TryGetValue(Str(m), out var mv)) mods.Add(mv);
                    foreach (var m in mods) ev.Add(Key(m));
                    ev.Add(Key(vk.Value)); ev.Add(Key(vk.Value, KEYUP));
                    for (int i = mods.Count - 1; i >= 0; i--) ev.Add(Key(mods[i], KEYUP));
                    break;
                }
                // "ping" and unknown ops: nothing to inject
            }
        }
        if (ev.Count == 0) return 0;
        return (int)SendInput((uint)ev.Count, ev.ToArray(), Marshal.SizeOf<INPUT>());
    }
}
