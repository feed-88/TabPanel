"""TabPanel agent: serves PC stats as JSON and the panel page over HTTP.

Windows only, Python standard library only (no pip install needed).
Run:  python agent.py [port]
Then open  http://<PC-IP>:8765/  on the tablet.
"""
import ctypes
import json
import os
import re
import socket
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import remote

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8765
HERE = os.path.dirname(os.path.abspath(__file__))
WEB = os.path.abspath(os.path.join(HERE, "..", "..", "web"))
HISTORY = 60  # samples kept for the sparklines

kernel32 = ctypes.windll.kernel32


class FILETIME(ctypes.Structure):
    _fields_ = [("lo", ctypes.c_uint32), ("hi", ctypes.c_uint32)]


class MEMSTATUS(ctypes.Structure):
    _fields_ = [
        ("dwLength", ctypes.c_uint32), ("dwMemoryLoad", ctypes.c_uint32),
        ("ullTotalPhys", ctypes.c_uint64), ("ullAvailPhys", ctypes.c_uint64),
        ("ullTotalPageFile", ctypes.c_uint64), ("ullAvailPageFile", ctypes.c_uint64),
        ("ullTotalVirtual", ctypes.c_uint64), ("ullAvailVirtual", ctypes.c_uint64),
        ("ullAvailExtendedVirtual", ctypes.c_uint64),
    ]


kernel32.GetTickCount64.restype = ctypes.c_uint64


def _ft(f):
    return (f.hi << 32) | f.lo


def cpu_times():
    idle, kern, user = FILETIME(), FILETIME(), FILETIME()
    kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kern), ctypes.byref(user))
    return _ft(idle), _ft(kern) + _ft(user)  # kernel time includes idle


def memory():
    m = MEMSTATUS()
    m.dwLength = ctypes.sizeof(m)
    kernel32.GlobalMemoryStatusEx(ctypes.byref(m))
    return m.ullTotalPhys, m.ullTotalPhys - m.ullAvailPhys


def disks():
    out = []
    mask = kernel32.GetLogicalDrives()
    for i in range(26):
        if not mask & (1 << i):
            continue
        root = chr(65 + i) + ":\\"
        if kernel32.GetDriveTypeW(root) != 3:  # fixed disks only
            continue
        try:
            total, used, _ = __import__("shutil").disk_usage(root)
        except OSError:
            continue
        out.append({"name": root[:2], "total": total, "used": used})
    return out


def net_bytes():
    """Total received/sent bytes from `netstat -e` (locale independent)."""
    try:
        txt = subprocess.run(["netstat", "-e"], capture_output=True, text=True,
                             creationflags=0x08000000, timeout=5).stdout
    except Exception:
        return None
    for line in txt.splitlines():
        nums = re.findall(r"\d+", line)
        if len(nums) == 2 and len(line.split()) == 3:
            return int(nums[0]), int(nums[1])
    return None


# ---------------------------------------------------------------- GPU / temps
# GPU load comes from the Windows "GPU Engine" performance counters (any vendor,
# same source as Task Manager), read by one long-lived PowerShell process.
PS_LOOP = r"""
$ErrorActionPreference='SilentlyContinue'
while ($true) {
  $g=@{}
  foreach ($s in (Get-Counter '\GPU Engine(*)\Utilization Percentage').CounterSamples) {
    if ($s.InstanceName -match '(luid_\S+?_phys_\d+)_eng_(\d+)_engtype_(.+)$') { $g["$($matches[1])|$($matches[2])|$($matches[3])"] += $s.CookedValue }
  }
  $m=0; foreach ($v in $g.Values) { if ($v -gt $m) { $m=$v } }
  $t=@(); foreach ($z in (Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature)) { $t += [math]::Round($z.CurrentTemperature/10-273.15,1) }
  '{"gpu":' + [math]::Round($m,1) + ',"acpi":[' + ($t -join ',') + ']}'
  Start-Sleep -Seconds 1
}
"""


def _gpu_reader():
    while True:
        try:
            p = subprocess.Popen(["powershell", "-NoProfile", "-NonInteractive", "-Command", PS_LOOP],
                                 stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True,
                                 creationflags=0x08000000)
            for line in p.stdout:
                try:
                    d = json.loads(line)
                except ValueError:
                    continue
                with lock:
                    state["gpu"] = min(100.0, float(d.get("gpu", 0)))
                    state["acpi"] = d.get("acpi") or []
            p.wait()
        except Exception:
            pass
        time.sleep(10)  # PowerShell died: retry later


def _nvidia():
    """GPU temperature from nvidia-smi, if an NVIDIA GPU/driver is present."""
    try:
        out = subprocess.run(["nvidia-smi", "--query-gpu=temperature.gpu", "--format=csv,noheader,nounits"],
                             capture_output=True, text=True, creationflags=0x08000000, timeout=4).stdout
        return float(out.split()[0])
    except Exception:
        return None


def _lhm():
    """CPU/GPU temps from the LibreHardwareMonitor web server (port 8085), if it is running."""
    import urllib.request
    try:
        data = json.loads(urllib.request.urlopen("http://127.0.0.1:8085/data.json", timeout=2).read())
    except Exception:
        return {}
    found = {}

    def walk(n):
        txt, val = n.get("Text", ""), n.get("Value", "")
        if isinstance(val, str) and "°C" in val:
            m = re.match(r"[\d.,]+", val.strip())
            if m:
                v = float(m.group(0).replace(",", "."))
                if re.match(r"(CPU Package|Core \(Tctl/Tdie\)|Core Max|CPU Total)$", txt):
                    found.setdefault("CPU", v)
                elif txt in ("GPU Core", "GPU Hot Spot"):
                    found.setdefault("GPU", v)
        for c in n.get("Children", []):
            walk(c)
    walk(data)
    return found


def temperatures(acpi):
    t = _lhm()
    if "GPU" not in t:
        n = _nvidia()
        if n is not None:
            t["GPU"] = n
    if "CPU" not in t and acpi:
        t["CPU"] = max(acpi)
    return t


state = {
    "cpu": 0.0, "down": 0.0, "up": 0.0, "gpu": None, "acpi": [], "temps": {},
    "cpu_hist": [], "ram_hist": [], "down_hist": [], "up_hist": [], "gpu_hist": [],
}
lock = threading.Lock()


def sampler():
    prev_idle, prev_total = cpu_times()
    prev_net, prev_net_t = net_bytes(), time.time()
    last_temp = 0
    while True:
        time.sleep(1)
        idle, total = cpu_times()
        d_total = total - prev_total
        cpu = 100.0 * (1 - (idle - prev_idle) / d_total) if d_total else 0.0
        prev_idle, prev_total = idle, total
        mem_total, mem_used = memory()
        down = up = None
        now = time.time()
        if now - prev_net_t >= 2:  # netstat is slowish, sample every 2 s
            cur = net_bytes()
            if cur and prev_net:
                dt = now - prev_net_t
                down = max(0, cur[0] - prev_net[0]) / dt
                up = max(0, cur[1] - prev_net[1]) / dt
            prev_net, prev_net_t = cur, now
        if now - last_temp >= 5:  # temperature sources can be slow
            last_temp = now
            with lock:
                acpi = list(state["acpi"])
            t = temperatures(acpi)
            with lock:
                state["temps"] = t
        with lock:
            state["cpu"] = round(cpu, 1)
            if down is not None:
                state["down"], state["up"] = down, up
            for key, val in (("cpu_hist", cpu), ("ram_hist", 100.0 * mem_used / mem_total),
                             ("down_hist", state["down"]), ("up_hist", state["up"]),
                             ("gpu_hist", state["gpu"] or 0.0)):
                h = state[key]
                h.append(round(val, 1))
                del h[:-HISTORY]


def snapshot():
    mem_total, mem_used = memory()
    with lock:
        s = dict(state)
        for k in ("cpu_hist", "ram_hist", "down_hist", "up_hist", "gpu_hist"):
            s[k] = list(state[k])
        s["temps"] = dict(state["temps"])
        s.pop("acpi", None)
    s.update({
        "host": socket.gethostname(),
        "uptime": int(kernel32.GetTickCount64() // 1000),
        "ram_total": mem_total, "ram_used": mem_used,
        "disks": disks(), "time": int(time.time()),
    })
    return s


PAGES = {"/": "panel.html", "/index.html": "panel.html", "/control": "control.html"}


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"  # keep-alive: the touchpad sends many small requests
    timeout = 60

    def _send(self, code, body, ctype):
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def _json(self, code, obj):
        self._send(code, json.dumps(obj).encode(), "application/json")

    def _is_local(self):
        return self.client_address[0] in ("127.0.0.1", "::1")

    def do_GET(self):
        path = self.path.split("?")[0]
        if path == "/api/stats":
            self._json(200, snapshot())
        elif path in PAGES:
            with open(os.path.join(WEB, PAGES[path]), "rb") as f:
                self._send(200, f.read(), "text/html; charset=utf-8")
        elif path == "/pin":
            # Only reachable from this PC itself: shows the pairing PIN.
            if not self._is_local():
                self._send(403, b"Apri questa pagina dal PC: http://localhost:%d/pin" % PORT, "text/plain; charset=utf-8")
                return
            html = ("<meta charset=utf-8><body style='font:24px sans-serif;padding:40px'>"
                    "<h2>TabPanel - PIN di associazione</h2>"
                    "<p style='font-size:64px;letter-spacing:12px;margin:10px 0'>%s</p>"
                    "<p>Inseriscilo sul tablet nella schermata Controllo.</p>"
                    "<p style='color:#666'>Dispositivi gi&agrave; associati: %d</p>" % (remote.get_pin(), remote.paired_count()))
            self._send(200, html.encode(), "text/html; charset=utf-8")
        else:
            self._send(404, b"not found", "text/plain")

    def do_POST(self):
        path = self.path.split("?")[0]
        try:
            n = int(self.headers.get("Content-Length", "0"))
            if n < 0 or n > 16384:
                self._json(413, {"error": "too large"})
                self.close_connection = True
                return
            body = json.loads(self.rfile.read(n) or b"{}")
            if not isinstance(body, dict):
                raise ValueError
        except (ValueError, TypeError):
            self._json(400, {"error": "bad request"})
            self.close_connection = True
            return
        if path == "/api/pair":
            status, token = remote.pair(body.get("pin", ""))
            if status == "ok":
                self._json(200, {"token": token})
            else:
                self._json(429 if status == "locked" else 403, {"error": status})
        elif path == "/api/input":
            if not remote.token_valid(self.headers.get("X-Token", "")):
                self._json(401, {"error": "unauthorized"})
                return
            ops = body.get("ops")
            if not isinstance(ops, list) or not all(isinstance(o, dict) for o in ops):
                self._json(400, {"error": "bad ops"})
                return
            self._json(200, {"ok": True, "n": remote.run_ops(ops)})
        else:
            self._json(404, {"error": "not found"})

    def log_message(self, *a):
        pass


DISCOVERY_PORT = 8766


def discovery_responder():
    """Answer the tablet's UDP broadcast "TABPANEL?" with this PC's name and HTTP port."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    try:
        sock.bind(("0.0.0.0", DISCOVERY_PORT))
    except OSError:
        return  # port busy (another agent): discovery is optional
    reply = json.dumps({"app": "tabpanel", "name": socket.gethostname(), "port": PORT}).encode()
    while True:
        try:
            data, addr = sock.recvfrom(256)
            if data.strip() == b"TABPANEL?":
                sock.sendto(reply, addr)
        except OSError:
            time.sleep(1)


def lan_ips():
    try:
        return sorted({i[4][0] for i in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET)
                       if not i[4][0].startswith("127.")})
    except OSError:
        return []


if __name__ == "__main__":
    threading.Thread(target=discovery_responder, daemon=True).start()
    threading.Thread(target=_gpu_reader, daemon=True).start()
    threading.Thread(target=sampler, daemon=True).start()
    print("TabPanel agent running. Open on the tablet (same Wi-Fi):")
    for ip in lan_ips():
        print("   http://%s:%d/" % (ip, PORT))
    print("PIN per il controllo da tablet: %s   (anche su http://localhost:%d/pin)" % (remote.get_pin(), PORT))
    print("Ctrl+C to stop.")
    try:
        ThreadingHTTPServer(("0.0.0.0", PORT), Handler).serve_forever()
    except KeyboardInterrupt:
        pass
