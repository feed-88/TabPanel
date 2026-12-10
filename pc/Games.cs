using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TabPanel;

/// <summary>An installed game found in the Steam or Epic library.</summary>
sealed record Game(string Id, string Name, string Src, string Art, string? CoverFile, string? Exe, string? LaunchUri, string? WorkDir, string? Args = null);

/// <summary>Finds installed games (Steam, Epic) and starts them. Only games found by the scan can be started:
/// the client sends an id, never a path or a command.</summary>
static class Games
{
    static readonly object Lock = new();
    static List<Game> _cache = new();
    static DateTime _cacheTime = DateTime.MinValue;
    static DateTime _lastLaunch = DateTime.MinValue;

    static readonly Regex SteamTools = new(
        @"Proton|Steam Linux Runtime|Steamworks Common|Redistributable|Steam Controller Configs|SteamVR Media Player",
        RegexOptions.IgnoreCase);

    public static List<Game> All()
    {
        lock (Lock)
        {
            if ((DateTime.UtcNow - _cacheTime).TotalSeconds > 30)
            {
                try { _cache = Scan(); } catch { _cache = new(); }
                _cacheTime = DateTime.UtcNow;
            }
            return _cache;
        }
    }

    public static Game? Find(string id) => All().FirstOrDefault(g => g.Id == id);

    static List<Game> Scan()
    {
        var list = new List<Game>();
        try { list.AddRange(ScanSteam()); } catch { }
        try { list.AddRange(ScanEpic()); } catch { }
        try { list.AddRange(ScanGog()); } catch { }
        return list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ------------------------------------------------------------ Steam
    static string? SteamPath()
    {
        string? p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        p ??= Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        p = p?.Replace('/', '\\');
        return p != null && Directory.Exists(p) ? p : null;
    }

    static IEnumerable<Game> ScanSteam()
    {
        string? steam = SteamPath();
        if (steam == null) yield break;
        var libs = new List<string> { steam };
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        var seen = new HashSet<string>();
        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var f in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                string txt;
                try { txt = File.ReadAllText(f); } catch { continue; }
                var id = Regex.Match(txt, "\"appid\"\\s+\"(\\d+)\"");
                var name = Regex.Match(txt, "\"name\"\\s+\"([^\"]*)\"");
                var flags = Regex.Match(txt, "\"StateFlags\"\\s+\"(\\d+)\"");
                if (!id.Success || !name.Success) continue;
                if (flags.Success && (long.Parse(flags.Groups[1].Value) & 4) == 0) continue;  // not fully installed
                if (SteamTools.IsMatch(name.Groups[1].Value)) continue;
                string appid = id.Groups[1].Value;
                if (!seen.Add(appid)) continue;
                string? cover = SteamCover(steam, appid);
                yield return new Game("steam:" + appid, name.Groups[1].Value, "steam", cover != null ? "img" : "none",
                    cover, null, "steam://rungameid/" + appid, null);
            }
        }
    }

    /// <summary>Cover art kept by the Steam client: wide header first, then the portrait poster, then any image.</summary>
    static string? SteamCover(string steam, string appid)
    {
        string cache = Path.Combine(steam, "appcache", "librarycache");
        foreach (var n in new[] { appid + "_header.jpg", appid + "_library_600x900.jpg" })
        {
            string p = Path.Combine(cache, n);
            if (File.Exists(p)) return p;
        }
        string dir = Path.Combine(cache, appid);
        if (!Directory.Exists(dir)) return null;
        var files = Directory.EnumerateFiles(dir, "*.jpg", SearchOption.AllDirectories).ToList();
        return files.FirstOrDefault(x => Path.GetFileName(x) == "header.jpg")
            ?? files.FirstOrDefault(x => Path.GetFileName(x) == "library_600x900.jpg")
            ?? files.FirstOrDefault();
    }

    // ------------------------------------------------------------ Epic
    static IEnumerable<Game> ScanEpic()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            Game? g = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                string app = S("AppName"), main = S("MainGameAppName"), name = S("DisplayName");
                if (app.Length == 0 || name.Length == 0 || B("bIsIncompleteInstall")) continue;
                if (main.Length > 0 && main != app) continue;  // add-on, not a game
                string loc = S("InstallLocation"), exe = S("LaunchExecutable");
                string? exePath = exe.Length > 0 && loc.Length > 0 ? Path.Combine(loc, exe) : null;
                if (exePath != null && !File.Exists(exePath)) exePath = null;
                string ns = S("CatalogNamespace"), item = S("CatalogItemId");
                string? uri = ns.Length > 0 && item.Length > 0
                    ? $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true" : null;
                if (uri == null && exePath == null) continue;
                g = new Game("epic:" + app, name, "epic", exePath != null ? "icon" : "none", null, exePath, uri, loc);
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ------------------------------------------------------------ GOG
    /// <summary>GOG Galaxy registers every installed game under HKLM\SOFTWARE\WOW6432Node\GOG.com\Games.</summary>
    static IEnumerable<Game> ScanGog()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var games = baseKey.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (games == null) yield break;
        foreach (var id in games.GetSubKeyNames())
        {
            Game? g = null;
            try
            {
                using var k = games.OpenSubKey(id);
                if (k == null) continue;
                string name = k.GetValue("gameName") as string ?? "";
                string exe = k.GetValue("exe") as string ?? "";
                string path = k.GetValue("path") as string ?? "";
                string depends = k.GetValue("dependsOn") as string ?? "";  // set for add-ons (DLC)
                string work = k.GetValue("workingDir") as string ?? "";
                string args = k.GetValue("launchParam") as string ?? "";
                if (name.Length == 0 || exe.Length == 0 || depends.Length > 0 || !File.Exists(exe)) continue;
                if (work.Length == 0 || !Directory.Exists(work)) work = path.Length > 0 && Directory.Exists(path) ? path : Path.GetDirectoryName(exe)!;
                g = new Game("gog:" + id, name, "gog", "icon", null, exe, null, work, args.Length > 0 ? args : null);
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    // ------------------------------------------------------------ cover / start
    /// <summary>Image bytes and content type for a game's tile, or null.</summary>
    public static (byte[] data, string type)? Cover(Game g)
    {
        try
        {
            if (g.CoverFile != null && File.Exists(g.CoverFile))
                return (File.ReadAllBytes(g.CoverFile), g.CoverFile.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
            if (g.Exe != null && File.Exists(g.Exe))
            {
                using var icon = Icon.ExtractAssociatedIcon(g.Exe);
                if (icon == null) return null;
                using var bmp = icon.ToBitmap();
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                return (ms.ToArray(), "image/png");
            }
        }
        catch { }
        return null;
    }

    /// <summary>Starts a game from the scan. Returns false if it is rate limited or fails.</summary>
    public static bool Launch(Game g)
    {
        lock (Lock)
        {
            if ((DateTime.UtcNow - _lastLaunch).TotalSeconds < 3) return false;
            _lastLaunch = DateTime.UtcNow;
        }
        try
        {
            if (g.LaunchUri != null)
                Process.Start(new ProcessStartInfo(g.LaunchUri) { UseShellExecute = true });
            else if (g.Exe != null)
                Process.Start(new ProcessStartInfo(g.Exe)
                {
                    UseShellExecute = true,
                    WorkingDirectory = g.WorkDir ?? Path.GetDirectoryName(g.Exe)!,
                    Arguments = g.Args ?? "",
                });
            else return false;
            return true;
        }
        catch { return false; }
    }
}
