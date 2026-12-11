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

## Aggiornamenti e nuove versioni

I file di installazione per Windows e Android vengono generati automaticamente a ogni nuova versione di TabPanel e pubblicati nella pagina [GitHub Releases](https://github.com/feed-88/TabPanel/releases/latest).

Non è necessario compilare manualmente il programma o configurare strumenti sul proprio computer: è sufficiente scaricare i file della versione desiderata dalla pagina delle release.

- **Windows:** scarica il file EXE e avvialo.
- **Android:** scarica il file APK e installalo sul tablet o sulla TV.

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
- Il rilevamento dei giochi Epic Games potrebbe non funzionare dopo modifiche al launcher Epic Games.
- TabPanel non è un sistema di streaming del desktop o dei giochi. Per lo streaming puoi valutare strumenti come Sunshine e Moonlight.

## Licenza

TabPanel è distribuito con [licenza MIT](LICENSE).
