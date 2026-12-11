# TabPanel

[English](README.md) | **Italiano**

Trasforma un tablet Android (anche datato, da Android 4.4) o una Android TV in un pannello di controllo per il tuo PC Windows. Monitora le prestazioni del sistema in tempo reale, usa il tablet come touchpad e tastiera remoti, controlla la riproduzione multimediale e avvia i giochi installati: tutto attraverso la rete locale.

[**Scarica l'ultima versione**](https://github.com/feed-88/TabPanel/releases/latest) · [Segnala un problema](https://github.com/feed-88/TabPanel/issues) · [Licenza MIT](LICENSE)

## Funzionalità

- **Monitoraggio in tempo reale** — CPU (anche per singolo core), GPU, RAM, rete, attività e spazio dei dischi. Visualizza valori attuali, medie, massimi e grafici degli ultimi cinque minuti.
- **Controllo remoto** — touchpad multitouch, tastiera con layout italiano, tasti multimediali, opzioni per puntatore e scorrimento e scorciatoie.
- **Avvio dei giochi** — rileva i giochi installati tramite Steam, Epic Games e GOG e li avvia sul PC con un tocco.
- **Supporto Android TV** — naviga nell'interfaccia e controlla il PC con il telecomando della TV.
- **Ricerca automatica del PC** — l'app Android individua il PC sulla rete locale e può ritrovarlo se cambia indirizzo IP.
- **Sensori hardware** — temperature, potenza e tensione tramite LibreHardwareMonitor oppure una GPU NVIDIA supportata.
- **Client Android leggero** — una WebView a schermo intero che mostra l'interfaccia ospitata dal PC.

## Come funziona

TabPanel è composto da due parti:

1. **Agente Windows** — un'applicazione autonoma che ospita il server HTTP locale, raccoglie le statistiche del sistema, gestisce gli input remoti e cerca i giochi nei launcher supportati.
2. **App Android** — si collega al PC attraverso la rete locale e mostra le pagine di monitoraggio, controllo e avvio dei giochi tramite WebView.

Il PC e il dispositivo Android devono essere collegati alla stessa rete locale. Non è necessario alcun servizio cloud.

## Download e installazione

Scarica l'ultima versione dalla pagina [GitHub Releases](https://github.com/feed-88/TabPanel/releases/latest).

| File | Dove installarlo | Requisiti |
|---|---|---|
| `TabPanel-<version>-win-x64.exe` | PC Windows | Windows a 64 bit |
| `TabPanel-<version>.apk` | Tablet Android o Android TV | Android 4.4 o superiore |

### PC Windows

1. Scarica e avvia il file `TabPanel-<version>-win-x64.exe` dalla release.
2. Quando Windows Firewall lo richiede, consenti l'accesso sulle **reti private**.
3. TabPanel compare nell'area di notifica, vicino all'orologio. Dal menu puoi aprire il pannello, visualizzare PIN e indirizzi di rete oppure attivare l'avvio automatico con Windows.

### Tablet Android o TV

1. Scarica e installa `TabPanel-<version>.apk` dalla release. Potrebbe essere necessario consentire l'installazione da origini sconosciute.
2. Avvia TabPanel: l'app cerca automaticamente i PC con l'agente attivo.
3. Seleziona il tuo PC. Se non compare, scegli **Indirizzo manuale** e inserisci `IP:8765`.
4. Per usare touchpad, tastiera o avvio giochi, apri **Controllo** e inserisci il PIN a sei cifre mostrato sul PC.

Per le istruzioni complete consulta la [guida PC](RELEASE/PC/LEGGIMI.txt) e la [guida Android](RELEASE/TABLET/LEGGIMI.txt).

## Compilazione dai sorgenti

### Agente Windows

Requisiti: Windows e SDK .NET 10.

```powershell
cd pc
dotnet publish -c Release -o out
```

La compilazione produce `out\TabPanel.exe`, un'applicazione autonoma in un singolo file.

### App Android

Lo script di compilazione Android utilizza JDK 17 e Android SDK (piattaforma `android-19` e build-tools). Cerca gli strumenti nella cartella `tabpanel-tools`, accanto a quella del progetto:

```text
tabpanel-tools/
  jdk/<jdk-17...>/
  sdk/platforms/android-19/android.jar
  sdk/build-tools/<versione>/
```

Poi esegui:

```powershell
cd android
.\build.ps1
```

Lo script produce `TabPanel.apk`. Se `debug.keystore` non esiste, ne genera uno. Questa chiave di debug è pensata per uso personale e test, non per la distribuzione sugli store.

## Pubblicazione automatica delle versioni

Il workflow GitHub Actions `.github/workflows/release.yml` compila automaticamente l'eseguibile Windows e l'APK Android quando viene pubblicato un tag nel formato `vMAJOR.MINOR.PATCH` (per esempio `v1.2.0`). Crea quindi una GitHub Release e allega:

- `TabPanel-1.2.0-win-x64.exe`
- `TabPanel-1.2.0.apk`

### Configurazione iniziale della firma Android

Per poter installare gli APK delle versioni successive come aggiornamenti, tutte le release devono essere firmate con la stessa chiave privata. Crea una chiave dedicata una sola volta, da conservare in un luogo sicuro:

```powershell
keytool -genkeypair -v -keystore tabpanel-release.keystore -alias tabpanel -keyalg RSA -keysize 4096 -validity 10000
```

Quando richiesto, scegli una password robusta e conserva sia la password sia il file `tabpanel-release.keystore`: se perdi la chiave non potrai più firmare aggiornamenti compatibili con quella installazione. **Per mantenere l'aggiornamento diretto dall'APK v1.1.0**, se possiedi ancora `android/debug.keystore` usato per firmare proprio quell'APK, puoi usare quel file come keystore, con alias `key` e password `android` (sia del keystore sia della chiave). Riutilizza questa chiave solo se sei certo che sia quella della release già installata; essendo una chiave di debug con password nota, è meno adatta a una distribuzione pubblica.

Copia la chiave in Base64 negli appunti:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("tabpanel-release.keystore")) | Set-Clipboard
```

Nel repository GitHub apri **Settings → Secrets and variables → Actions** e crea questi quattro *repository secrets*:

| Secret | Valore |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | Contenuto Base64 copiato negli appunti |
| `ANDROID_KEYSTORE_PASSWORD` | Password del keystore |
| `ANDROID_KEY_ALIAS` | `tabpanel` |
| `ANDROID_KEY_PASSWORD` | Password della chiave |

Non caricare mai il keystore nel repository. Il file è escluso da `.gitignore`.

### Pubblicare una nuova versione

Dopo aver salvato le modifiche sul branch `main`, crea e pubblica un tag:

```powershell
git tag v1.2.0
git push origin v1.2.0
```

Sostituisci `1.2.0` con la nuova versione. Il workflow legge il tag, aggiorna i metadati di versione Android e Windows, compila entrambi i pacchetti e pubblica la release. Il numero versione Android viene derivato dal tag.

**Nota:** se sul dispositivo è già installato un APK firmato con la vecchia chiave di debug, la prima installazione della release con la nuova chiave dedicata richiede di disinstallare la vecchia app. Le release successive potranno essere installate come normali aggiornamenti. I dati locali dell'app potrebbero andare persi durante la disinstallazione.

## Struttura del repository

| Percorso | Contenuto |
|---|---|
| `pc/` | Agente Windows scritto in C# / .NET 10 (WinForms) |
| `android/` | Sorgenti dell'app Android, risorse e script di compilazione |
| `panel.html`, `control.html`, `games.html` | Interfaccia web incorporata nell'eseguibile Windows |
| `RELEASE/PC/` | Guida all'installazione e all'uso su Windows |
| `RELEASE/TABLET/` | Guida all'installazione e all'uso su Android |
| `agent.py`, `remote.py` | Vecchi file dell'agente Python, sostituito dall'agente C# |

## Rete e sicurezza

- TabPanel utilizza **HTTP non cifrato** sulla rete locale. Usalo soltanto su una rete fidata.
- Il controllo remoto e l'avvio dei giochi richiedono l'associazione tramite un **PIN a sei cifre** visualizzato sul PC.
- Dopo cinque PIN errati in un minuto, l'associazione viene temporaneamente bloccata per un minuto.
- Le pagine web e l'endpoint delle statistiche di sistema sono accessibili a chiunque si trovi sulla stessa rete: non richiedono il PIN.
- Le informazioni sui dispositivi associati e il PIN sono salvati in `%APPDATA%\TabPanel\config.json`. Per reimpostare il PIN e scollegare i dispositivi, chiudi TabPanel, elimina il file e riavvia l'agente.
- L'app Android può avviare soltanto i giochi individuati dalla scansione: non accetta comandi o percorsi arbitrari.

**Importante:** non esporre direttamente TabPanel a Internet e non utilizzarlo su reti non fidate.

## Limitazioni note

- Windows non consente il controllo remoto delle finestre avviate come amministratore, della schermata di blocco o delle richieste UAC.
- I giochi vengono avviati nella sessione Windows attualmente aperta; non possono partire se il PC è bloccato.
- Le compilazioni Android locali usano una chiave di debug; le release GitHub usano la chiave persistente configurata nei repository secrets.
- Il rilevamento dei giochi Epic Games potrebbe non funzionare dopo modifiche al launcher Epic Games.
- TabPanel non è un sistema di streaming del desktop o dei giochi. Per lo streaming puoi valutare strumenti come Sunshine e Moonlight.

## Licenza

TabPanel è distribuito con [licenza MIT](LICENSE).
