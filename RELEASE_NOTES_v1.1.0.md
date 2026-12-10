# TabPanel v1.1.0

Trasforma un tablet Android (anche vecchio, da Android 4.4) o una Android TV in un pannello per il tuo PC Windows: statistiche in tempo reale, touchpad e tastiera remoti, avvio dei giochi. Funziona sulla rete locale.

## Cosa scaricare

| File | Dove si installa | Note |
|---|---|---|
| **`TabPanel.exe`** | PC Windows 64 bit | File unico: non servono Python né .NET |
| **`TabPanel.apk`** | Tablet Android 4.4+ e Android TV | Android 4.4 o superiore |

## Installazione in breve

**PC**
1. Copia `TabPanel.exe` in una cartella a tua scelta e avvialo.
2. Consenti l'accesso alle **reti private** nel firewall di Windows.
3. Compare un'icona vicino all'orologio. Da lì: apri il pannello, vedi il PIN e gli indirizzi, attiva l'avvio con Windows.

**Tablet o TV**
1. Abilita "Origini sconosciute" e installa `TabPanel.apk`. Se c'è già una versione precedente, si aggiorna sopra.
2. Avvia l'app: trova il PC da sola. Se non compare, usa "Indirizzo manuale" e scrivi `IP:8765`.
3. Per il touchpad e la tastiera: apri **Controllo** e inserisci il PIN a 6 cifre che vedi sul PC.

PC e tablet devono essere sulla stessa rete Wi-Fi.

## Novità

- **Nuovo pannello:** riepilogo e schede per CPU, core della CPU, GPU, RAM, rete, disco (I/O) e spazio dischi, con valore attuale, media, massimo e grafico degli ultimi 5 minuti. Tema chiaro/scuro, schede nascondibili e pulsante Reset.
- **Giochi:** elenco dei giochi installati con **Steam**, **Epic Games** e **GOG**, divisi per launcher, e avvio con un tocco.
- **Controllo:** tasti multimediali, opzioni per velocità del puntatore e dello scorrimento, direzione dello scorrimento, pulsante Annulla nella schermata del PIN.
- **Android TV:** l'app compare tra le app della TV e si comanda con il telecomando (frecce = mouse, OK = clic, Indietro = menu).
- **Agente in C# (.NET 10):** sostituisce quello in Python; un solo `.exe` con icona nell'area di notifica e avvio automatico opzionale. Il PIN e i dispositivi già associati restano validi.
- **Temperature, potenza e tensione:** disponibili con LibreHardwareMonitor (web server sulla porta 8085, come amministratore) oppure con una GPU NVIDIA. Se non ci sono, le righe si nascondono.

## Sicurezza

- Il traffico è in **HTTP non cifrato**: usa TabPanel solo su una rete fidata.
- Il controllo (mouse, tastiera, avvio giochi) richiede un **PIN a 6 cifre** visibile solo dal PC. Dopo 5 PIN errati in un minuto l'associazione si blocca per un minuto.
- Le pagine e le statistiche non richiedono il PIN: sono visibili a chiunque sia sulla stessa rete.
- Dal tablet si possono avviare solo i giochi trovati dalla scansione, mai comandi o percorsi arbitrari.

## Limiti noti

- Windows non permette di comandare finestre avviate come amministratore, la schermata di blocco e le richieste UAC.
- I giochi partono nella sessione Windows aperta: con il PC bloccato non partono.
- L'APK è firmato con una **chiave di debug**: va bene per uso personale, non per la pubblicazione su store.
- Il rilevamento dei giochi Epic Games dipende dai file del launcher e può non funzionare dopo alcuni suoi aggiornamenti.
- Non è un sistema di streaming video: per vedere il desktop o giocare in streaming usa Sunshine e Moonlight.

## Licenza

MIT. Il file `TabPanel.exe` include il runtime .NET (licenza MIT).
