package it.local.tabpanel;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.DialogInterface;
import android.graphics.Color;
import android.net.DhcpInfo;
import android.net.wifi.WifiManager;
import android.os.Bundle;
import android.os.Handler;
import android.text.InputType;
import android.view.KeyEvent;
import android.view.View;
import android.view.WindowManager;
import android.webkit.ValueCallback;
import android.webkit.WebSettings;
import android.webkit.CookieManager;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.EditText;

import org.json.JSONObject;

import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.HttpURLConnection;
import java.net.URL;
import java.io.OutputStream;
import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.util.UUID;
import java.util.ArrayList;
import java.util.List;

/** Full-screen WebView showing the TabPanel page served by the PC agent. */
public class MainActivity extends Activity {
    private static final String PREFS = "tabpanel";
    private static final String KEY_ADDR = "addr";   // host:port
    private static final String KEY_NAME = "name";   // PC host name, used to re-find it
    private static final String KEY_DEVICE_ID = "device_id";
    private static final String KEY_TOKEN = "device_token";
    private static final int DISCOVERY_PORT = 8766;
    private static final long RETRY_MS = 3000;

    private WebView web;
    private final Handler handler = new Handler();
    private boolean dialogOpen = false;
    private boolean searching = false;

    private final Runnable reload = new Runnable() {
        @Override public void run() { onRetry(); }
    };

    /** One PC found on the network. */
    private static class Pc {
        String ip, name; int port;
        String label() { return name + "  (" + ip + ")"; }
        String addr() { return ip + ":" + port; }
    }

    private interface Found { void done(List<Pc> pcs); }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        web = new WebView(this);
        web.setBackgroundColor(Color.parseColor("#0b0f14"));
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setCacheMode(WebSettings.LOAD_NO_CACHE);
        web.setWebViewClient(new WebViewClient() {
            @Override
            public void onReceivedError(WebView v, int code, String desc, String url) {
                v.loadData("<body style='background:#0b0f14;color:#8b98a5;font:20px sans-serif;"
                        + "text-align:center;padding-top:20%'>PC non raggiungibile<br><br>"
                        + "<small>Lo cerco di nuovo... tieni premuto per scegliere un PC</small></body>",
                        "text/html; charset=utf-8", null);
                handler.removeCallbacks(reload);
                handler.postDelayed(reload, RETRY_MS);
            }
        });
        web.setOnLongClickListener(new View.OnLongClickListener() {
            @Override public boolean onLongClick(View v) {
                // On the control page (touchpad/keyboard) a held finger must not open the picker.
                String u = web.getUrl();
                if (u == null || !u.contains("/control")) showPicker();
                return true;
            }
        });
        web.setLongClickable(true);
        setContentView(web);
        web.setFocusable(true);
        web.setFocusableInTouchMode(true);
        web.requestFocus();
        hideBars();

        discoverAtStartup();
    }

    private String deviceId() {
        String id = pref(KEY_DEVICE_ID);
        if (id.length() == 0) {
            id = UUID.randomUUID().toString();
            getSharedPreferences(PREFS, MODE_PRIVATE).edit().putString(KEY_DEVICE_ID, id).commit();
        }
        return id;
    }

    private void discoverAtStartup() {
        discover(new Found() {
            @Override public void done(List<Pc> pcs) {
                String savedName = pref(KEY_NAME), savedAddr = pref(KEY_ADDR);
                Pc selected = null;
                for (Pc p : pcs) {
                    if (savedName.length() > 0 && p.name.equalsIgnoreCase(savedName)) { selected = p; break; }
                    if (savedName.length() == 0 && savedAddr.startsWith(p.ip + ":")) { selected = p; break; }
                }
                if (selected != null) { save(selected.addr(), selected.name); ensurePairedAndLoad(); }
                else if (pcs.size() == 1) { save(pcs.get(0).addr(), pcs.get(0).name); ensurePairedAndLoad(); }
                else if (pcs.size() > 1) showResults(pcs);
                else if (savedAddr.length() > 0) ensurePairedAndLoad();
                else showResults(pcs);
            }
        });
    }

    private String baseUrl() {
        String a = pref(KEY_ADDR);
        if (!a.startsWith("http")) a = "http://" + a;
        return a.endsWith("/") ? a : a + "/";
    }

    private void ensurePairedAndLoad() {
        String token = pref(KEY_TOKEN);
        if (token.length() == 0) {
            String cookies = CookieManager.getInstance().getCookie(baseUrl());
            if (cookies != null) {
                for (String part : cookies.split(";")) {
                    String[] kv = part.trim().split("=", 2);
                    if (kv.length == 2 && "tp_token".equals(kv[0])) {
                        token = kv[1];
                        getSharedPreferences(PREFS, MODE_PRIVATE).edit().putString(KEY_TOKEN, token).commit();
                        break;
                    }
                }
            }
        }
        if (pref(KEY_ADDR).length() == 0) return;
        if (token.length() == 0) promptPin();
        else validateTokenAndLoad(token);
    }

    private void validateTokenAndLoad(final String token) {
        new Thread(new Runnable() {
            @Override public void run() {
                int status = 0;
                HttpURLConnection c = null;
                try {
                    c = (HttpURLConnection) new URL(baseUrl() + "api/games").openConnection();
                    c.setRequestMethod("GET");
                    c.setConnectTimeout(4000);
                    c.setReadTimeout(4000);
                    c.setRequestProperty("X-Token", token);
                    c.setRequestProperty("X-Device-ID", deviceId());
                    status = c.getResponseCode();
                    if (status >= 200 && status < 300) {
                        java.io.InputStream in = c.getInputStream();
                        while (in.read() != -1) { }
                        in.close();
                    }
                } catch (Exception ignore) {
                } finally { if (c != null) c.disconnect(); }
                final int result = status;
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        if (result == 401) {
                            getSharedPreferences(PREFS, MODE_PRIVATE).edit().remove(KEY_TOKEN).commit();
                            CookieManager.getInstance().setCookie(baseUrl(), "tp_token=; Max-Age=0; Path=/");
                            promptPin();
                        } else {
                            setWebCookies(token);
                            load();
                        }
                    }
                });
            }
        }).start();
    }

    private void setWebCookies(String token) {
        CookieManager cm = CookieManager.getInstance();
        cm.setAcceptCookie(true);
        if (token != null && token.length() > 0) cm.setCookie(baseUrl(), "tp_token=" + token + "; Path=/");
        cm.setCookie(baseUrl(), "tp_device_id=" + deviceId() + "; Path=/");
    }

    private void promptPin() {
        if (dialogOpen || isFinishing()) return;
        dialogOpen = true;
        final EditText pin = new EditText(this);
        pin.setSingleLine(true);
        pin.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
        pin.setFilters(new android.text.InputFilter[] { new android.text.InputFilter.LengthFilter(6) });
        new AlertDialog.Builder(this)
                .setTitle("Associa questo dispositivo")
                .setMessage("Inserisci il PIN mostrato sul PC per autorizzare il collegamento.")
                .setView(pin)
                .setCancelable(false)
                .setNegativeButton("Annulla", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) {
                        dialogOpen = false;
                        showPicker();
                    }
                })
                .setPositiveButton("Associa", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) {
                        pairWithPin(pin.getText().toString());
                    }
                }).show();
    }

    private void pairWithPin(final String value) {
        if (value.length() != 6) {
            dialogOpen = false;
            showPairError("Il PIN deve contenere 6 cifre.");
            return;
        }
        final String id = deviceId();
        new Thread(new Runnable() {
            @Override public void run() {
                int status = 0;
                String response = "";
                HttpURLConnection c = null;
                try {
                    c = (HttpURLConnection) new URL(baseUrl() + "api/pair").openConnection();
                    c.setRequestMethod("POST");
                    c.setConnectTimeout(5000);
                    c.setReadTimeout(5000);
                    c.setDoOutput(true);
                    c.setRequestProperty("Content-Type", "application/json");
                    JSONObject payload = new JSONObject();
                    payload.put("pin", value);
                    payload.put("deviceId", id);
                    byte[] data = payload.toString().getBytes("UTF-8");
                    c.setFixedLengthStreamingMode(data.length);
                    OutputStream out = c.getOutputStream();
                    out.write(data);
                    out.close();
                    status = c.getResponseCode();
                    BufferedReader reader = new BufferedReader(new InputStreamReader(
                            status >= 400 ? c.getErrorStream() : c.getInputStream(), "UTF-8"));
                    String line;
                    StringBuilder body = new StringBuilder();
                    while ((line = reader.readLine()) != null) body.append(line);
                    reader.close();
                    response = body.toString();
                } catch (Exception e) {
                    response = e.getMessage() == null ? "Connessione non riuscita" : e.getMessage();
                } finally { if (c != null) c.disconnect(); }
                final int result = status;
                final String body = response;
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        dialogOpen = false;
                        if (result == 200) {
                            try {
                                String token = new JSONObject(body).getString("token");
                                getSharedPreferences(PREFS, MODE_PRIVATE).edit().putString(KEY_TOKEN, token).commit();
                                setWebCookies(token);
                                load();
                            } catch (Exception e) { showPairError("Risposta non valida dal PC."); }
                        } else if (result == 429) showPairError("Troppi tentativi per questo dispositivo. Riprova tra un minuto.");
                        else if (result == 403) showPairError("PIN errato. Riprova.");
                        else showPairError("PC non raggiungibile o errore di associazione.");
                    }
                });
            }
        }).start();
    }

    private void showPairError(String message) {
        new AlertDialog.Builder(this).setTitle("TabPanel").setMessage(message)
                .setPositiveButton("Riprova", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { promptPin(); }
                }).setNegativeButton("Annulla", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { showPicker(); }
                }).show();
    }

    private String pref(String k) {
        return getSharedPreferences(PREFS, MODE_PRIVATE).getString(k, "");
    }

    private void save(String addr, String name) {
        getSharedPreferences(PREFS, MODE_PRIVATE).edit()
                .putString(KEY_ADDR, addr).putString(KEY_NAME, name).commit();
    }

    private void load() {
        String a = pref(KEY_ADDR);
        if (a.length() == 0 || dialogOpen) return;
        if (!a.startsWith("http")) a = "http://" + a;
        setWebCookies(pref(KEY_TOKEN));
        web.loadUrl(a);
    }

    /** The saved PC did not answer: look for it again (its IP may have changed) and retry. */
    private void onRetry() {
        if (dialogOpen || searching) return;
        final String name = pref(KEY_NAME);
        if (name.length() == 0) { load(); return; }
        discover(new Found() {
            @Override public void done(List<Pc> pcs) {
                for (Pc p : pcs) {
                    if (p.name.equalsIgnoreCase(name)) { save(p.addr(), p.name); break; }
                }
                load();
            }
        });
    }

    // ---------------------------------------------------------------- discovery

    /** Broadcast "TABPANEL?" over UDP and collect the answers for ~2.5 seconds. */
    private void discover(final Found cb) {
        searching = true;
        new Thread(new Runnable() {
            @Override public void run() {
                final List<Pc> found = new ArrayList<Pc>();
                DatagramSocket sock = null;
                try {
                    sock = new DatagramSocket();
                    sock.setBroadcast(true);
                    sock.setSoTimeout(300);
                    byte[] q = "TABPANEL?".getBytes();
                    List<InetAddress> targets = new ArrayList<InetAddress>();
                    targets.add(InetAddress.getByName("255.255.255.255"));
                    try {
                        WifiManager wm = (WifiManager) getSystemService(Context.WIFI_SERVICE);
                        DhcpInfo d = wm.getDhcpInfo();
                        int bc = (d.ipAddress & d.netmask) | ~d.netmask;
                        targets.add(InetAddress.getByAddress(new byte[] {
                                (byte) (bc & 0xff), (byte) ((bc >> 8) & 0xff),
                                (byte) ((bc >> 16) & 0xff), (byte) ((bc >> 24) & 0xff)}));
                    } catch (Exception ignore) { }
                    long end = System.currentTimeMillis() + 2500;
                    long nextSend = 0;
                    byte[] buf = new byte[512];
                    while (System.currentTimeMillis() < end) {
                        if (System.currentTimeMillis() >= nextSend) {
                            for (InetAddress t : targets) {
                                try { sock.send(new DatagramPacket(q, q.length, t, DISCOVERY_PORT)); }
                                catch (Exception ignore) { }
                            }
                            nextSend = System.currentTimeMillis() + 800;
                        }
                        try {
                            DatagramPacket r = new DatagramPacket(buf, buf.length);
                            sock.receive(r);
                            JSONObject j = new JSONObject(new String(r.getData(), 0, r.getLength()));
                            if (!"tabpanel".equals(j.optString("app"))) continue;
                            Pc p = new Pc();
                            p.ip = r.getAddress().getHostAddress();
                            p.name = j.optString("name", p.ip);
                            p.port = j.optInt("port", 8765);
                            boolean dup = false;
                            for (Pc o : found) if (o.ip.equals(p.ip)) dup = true;
                            if (!dup) found.add(p);
                        } catch (java.net.SocketTimeoutException ignore) {
                        } catch (Exception ignore) { }
                    }
                } catch (Exception ignore) {
                } finally {
                    if (sock != null) sock.close();
                }
                runOnUiThread(new Runnable() {
                    @Override public void run() { searching = false; cb.done(found); }
                });
            }
        }).start();
    }

    // ---------------------------------------------------------------- dialogs

    private void showPicker() {
        if (dialogOpen || searching) return;
        dialogOpen = true;
        handler.removeCallbacks(reload);
        final AlertDialog wait = new AlertDialog.Builder(this)
                .setTitle("TabPanel")
                .setMessage("Cerco i PC sulla rete...")
                .setCancelable(pref(KEY_ADDR).length() != 0)
                .setOnCancelListener(new DialogInterface.OnCancelListener() {
                    @Override public void onCancel(DialogInterface d) { closed(); }
                })
                .show();
        discover(new Found() {
            @Override public void done(final List<Pc> pcs) {
                if (!wait.isShowing()) return; // user cancelled meanwhile
                wait.dismiss();
                showResults(pcs);
            }
        });
    }

    private void showResults(final List<Pc> pcs) {
        String[] labels = new String[pcs.size()];
        for (int i = 0; i < labels.length; i++) labels[i] = pcs.get(i).label();
        AlertDialog.Builder b = new AlertDialog.Builder(this)
                .setTitle(pcs.isEmpty() ? "Nessun PC trovato" : "Scegli il PC")
                .setCancelable(pref(KEY_ADDR).length() != 0)
                .setNeutralButton("Indirizzo manuale", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { askManual(); }
                })
                .setNegativeButton("Cerca ancora", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) {
                        dialogOpen = false; showPicker();
                    }
                })
                .setOnCancelListener(new DialogInterface.OnCancelListener() {
                    @Override public void onCancel(DialogInterface d) { closed(); }
                });
        if (pcs.isEmpty()) {
            b.setMessage("Controlla che l'agente sia avviato sul PC e che tablet e PC siano sulla stessa rete Wi-Fi.");
        } else {
            b.setItems(labels, new DialogInterface.OnClickListener() {
                @Override public void onClick(DialogInterface d, int which) {
                    Pc p = pcs.get(which);
                    save(p.addr(), p.name);
                    dialogOpen = false;
                    ensurePairedAndLoad();
                }
            });
        }
        b.show();
    }

    private void askManual() {
        final EditText in = new EditText(this);
        in.setSingleLine(true);
        in.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        in.setText(pref(KEY_ADDR).length() == 0 ? "192.168.1.100:8765" : pref(KEY_ADDR));
        new AlertDialog.Builder(this)
                .setTitle("Indirizzo del PC (IP:porta)")
                .setView(in)
                .setPositiveButton("OK", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) {
                        save(in.getText().toString().trim(), ""); // no name: fixed address
                        ensurePairedAndLoad();
                    }
                })
                .setOnDismissListener(new DialogInterface.OnDismissListener() {
                    @Override public void onDismiss(DialogInterface d) { closed(); }
                })
                .show();
    }

    private void closed() {
        dialogOpen = false;
        hideBars();
        ensurePairedAndLoad();
    }

    private void hideBars() {
        getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                | View.SYSTEM_UI_FLAG_FULLSCREEN
                | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
    }

    private boolean onControlPage() {
        String u = web.getUrl();
        return u != null && u.contains("/control");
    }

    /** TV remote: on the control page Back opens/closes the page's own menu; elsewhere it exits. */
    @Override
    public void onBackPressed() {
        if (onControlPage()) {
            web.evaluateJavascript("window.tpBack?tpBack():false", new ValueCallback<String>() {
                @Override public void onReceiveValue(String v) {
                    if (!"true".equals(v)) finish();
                }
            });
        } else {
            super.onBackPressed();
        }
    }

    /** TV remote: on the panel page, holding OK (or Menu) opens the PC picker. */
    @Override
    public boolean dispatchKeyEvent(KeyEvent e) {
        int k = e.getKeyCode();
        if (e.getAction() == KeyEvent.ACTION_DOWN && !onControlPage()) {
            boolean ok = (k == KeyEvent.KEYCODE_DPAD_CENTER || k == KeyEvent.KEYCODE_ENTER)
                    && e.getRepeatCount() == 4;
            if (ok || (k == KeyEvent.KEYCODE_MENU && e.getRepeatCount() == 0)) {
                showPicker();
                return true;
            }
        }
        return super.dispatchKeyEvent(e);
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus) hideBars();
    }

    @Override protected void onDestroy() {
        handler.removeCallbacks(reload);
        web.destroy();
        super.onDestroy();
    }
}
