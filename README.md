# TabPanel

Trasforma un tablet Android (anche vecchio, da Android 4.4) o una Android TV in un pannello di controllo per il tuo PC Windows: statistiche in tempo reale, touchpad e tastiera remoti, avvio dei giochi.

Funziona sulla rete locale: PC e tablet devono essere sulla stessa rete Wi-Fi.

## Funzioni

- **Pannello**: CPU (anche per singolo core), GPU, RAM, rete, I/O disco e spazio dischi, con valore attuale, media, massimo e grafico degli ultimi 5 minuti. Tema chiaro/scuro e schede personalizzabili.
- **Controllo**: touchpad multitouch, tastiera (layout italiano), tasti multimediali, scorciatoie. Sulle Android TV si usa il telecomando.
- **Giochi**: elenca i giochi installati con Steam, Epic Games e GOG e li avvia con un tocco.
- **Scoperta automatica**: il tablet trova il PC da solo (broadcast UDP) e lo ritrova se cambia IP.
- **Temperature, potenza e tensione**: con [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (web server sulla porta 8085, come amministratore) oppure con una GPU NVIDIA.

## Struttura

| Percorso | Contenuto |
|---|---|
| `pc/` | Agente Windows in C# (.NET 10, WinForms): server HTTP, statistiche, iniezione input, scansione giochi |
| `panel.html`, `control.html`, `games.html` | Pagine web mostrate sul tablet; sono incorporate nell'exe |
| `android/` | App Android: una WebView a schermo intero che trova il PC e mostra le pagine |
| `agent.py`, `remote.py` | Vecchio agente in Python, sostituito da quello C# (stesso formato di configurazione) |
| `RELEASE/` | Istruzioni d'uso (`LEGGIMI.txt`) per PC e tablet |

## Uso rapido

**PC** (Windows 64 bit): scarica `TabPanel.exe` dalle [Release](../../releases), avvialo e consenti l'accesso alle reti private nel firewall. Compare un'icona vicino all'orologio: da lì puoi aprire il pannello, vedere il PIN e gli indirizzi, attivare l'avvio con Windows. Non servono Python né .NET.

**Tablet**: installa `TabPanel.apk` (abilita "Origini sconosciute"), avvia l'app e scegli il tuo PC dall'elenco. Se non compare, usa "Indirizzo manuale" e inserisci `IP:8765`.

Istruzioni complete: [`RELEASE/PC/LEGGIMI.txt`](RELEASE/PC/LEGGIMI.txt) e [`RELEASE/TABLET/LEGGIMI.txt`](RELEASE/TABLET/LEGGIMI.txt).

## Compilare

### Agente PC

Serve l'SDK .NET 10.

```powershell
cd pc
dotnet publish -c Release -o out
```

Produce `out\TabPanel.exe`, un file unico che non richiede .NET.

### App Android

`android/build.ps1` compila senza Gradle (aapt2, javac, d8, apksigner). Cerca JDK 17 e Android SDK (piattaforma `android-19` e build-tools) in una cartella `tabpanel-tools` accanto a quella del progetto:

```
tabpanel-tools/
  jdk/<jdk-17...>/
  sdk/platforms/android-19/android.jar
  sdk/build-tools/<versione>/
```

```powershell
cd android
.\build.ps1
```

Produce `TabPanel.apk`. Se `debug.keystore` non esiste, lo script ne genera uno nuovo (chiave di debug, non per la pubblicazione).

## Porte

| Porta | Protocollo | Uso |
|---|---|---|
| 8765 | TCP | Server HTTP (cambiabile: `TabPanel.exe 9000`) |
| 8766 | UDP | Scoperta automatica del PC |

## Sicurezza

- Il traffico è in **HTTP non cifrato**: usa TabPanel solo su una rete fidata.
- Il controllo (mouse, tastiera, avvio giochi) richiede l'associazione con un **PIN a 6 cifre** che si vede solo dal PC. Dopo 5 PIN errati in un minuto l'associazione si blocca per un minuto.
- PIN e token dei tablet associati sono in `%APPDATA%\TabPanel\config.json`. Per cambiare PIN e scollegare tutti i tablet: chiudi TabPanel, cancella il file e riavvia.
- Le pagine e `/api/stats` (statistiche) non richiedono il PIN: sono visibili a chiunque sia sulla stessa rete.
- Dal tablet si possono avviare solo i giochi trovati dalla scansione, mai comandi o percorsi arbitrari.
- Windows non permette di comandare finestre avviate come amministratore, la schermata di blocco e le richieste UAC.
