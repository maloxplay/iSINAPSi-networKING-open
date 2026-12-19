<p align="center"><img src="docs/img/banner.png" alt="iSINAPSi | networKING 16.21 · Il coltellino svizzero DEFINITIVO per tecnici di rete, sistemisti e professionisti ICT" width="100%"></p>

<p align="center"><a href="README.en.md"><img src="docs/img/badges.png" alt="Windows x64 · Portable · .NET 10 · Avalonia · 16.21"></a></p>

<p align="center"><b>🇮🇹 Italiano</b> · <a href="README.en.md">🇬🇧 English</a></p>

# iSINAPSi | networKING 16.21

## Il coltellino svizzero DEFINITIVO per tecnici di rete, sistemisti e professionisti ICT

<div align="justify">

**Un software che aumenta la velocità e la qualità del lavoro di ogni tecnico o ingegnere di rete, in un'unica app.** Scansione dei dispositivi, mappa di rete, qualità della linea, speed test, Wi-Fi, conflitti IP, VLAN, terminale e rapporti: tutti gli strumenti del mestiere, in una sola finestra.

</div>

<div align="justify">

> **Origine.** iSINAPSi | networKING fa parte dei **primi software creati nel piccolo Comune di Sigillo (PG)** e proviene da anni di script fatti a mano, fin dalle origini di **EXTREME Computer** nel 2000, il primo negozio di Informatica di Manuele Cesarini. Con l'aiuto e la collaborazione di **Simone Gubinelli**.

</div>

<p align="center"><b>Open source · GPL-3.0</b></p>

<div align="justify">

> **Provato sul campo.** Manuele Cesarini ha collaudato la versione 16.21 sul campo: funziona.

</div>

---

## Perché networKING

<div align="justify">

Quante ore si perdono a capire se il problema è nella rete locale, dal gestore o più lontano? Quante volte un conflitto di IP resta invisibile, o una scansione si ferma proprio sulla porta che serviva? networKING nasce per il campo: apre gli strumenti giusti al momento giusto e mostra subito dove intervenire.

</div>

| Domanda sul campo | Lo strumento |
|---|---|
| Chi c'è in rete e quali porte sono aperte? | 🔍 Scansione dei dispositivi |
| Come sono collegati gli apparati? | 🗺️ Mappa di rete |
| Il problema è nella rete locale, dal gestore o su Internet? | 🚦 Qualità rete |
| Quanto va davvero la linea? | ⚡ Speed test |
| Quale canale Wi-Fi è libero? | 📶 Grafico Wi-Fi |
| Due apparati hanno lo stesso IP? | ⚠️ Conflitti IP e VLAN |
| Quali telecamere IP ci sono in rete e quali flussi funzionano? | 📹 TVCC (ONVIF e RTSP) |

---

## Gli strumenti del coltellino

### 🔍 Scansione dei dispositivi

<div align="justify">

- **Lampo**, **Rapida** e **Approfondita**: dal solo rilevamento degli apparati fino all'analisi completa di porte, servizi, versioni e certificati TLS.
- **Preset** di scansione e preset di ritmo **Prudente**, **Normale** e **Aggressivo**, con rallentamento automatico sugli apparati che scartano le connessioni e ritentativo finale delle porte senza risposta.
- Produttore dal MAC, tipo di apparato, stima del sistema operativo, porte aperte, RTT e TTL.
- **«Resta in ascolto»**: dopo la scansione l'app continua a sorvegliare la rete e segnala i nuovi dispositivi quando compaiono.
- **«Esporta XML (nmap)»**: la scansione in XML compatibile con nmap, per gli strumenti professionali del settore.

</div>

<p align="center"><img src="docs/img/02-scansione-approfondita.png" alt="Scansione approfondita dei dispositivi" width="100%"></p>

### 🗺️ Mappa di rete

<div align="justify">

Disegna gli apparati e i collegamenti della rete, con icone per router, switch, firewall, server, stampanti, telefoni e altri dispositivi. I collegamenti si possono aggiungere, modificare o eliminare a mano; la mappa si esporta come immagine per la documentazione del cliente.

</div>

<p align="center"><img src="docs/img/03-mappa-rete.png" alt="Mappa di rete" width="100%"></p>

### 🚦 Qualità rete: tre indici, un verdetto, un semaforo

<div align="justify">

Misura in background, tratta per tratta, quanto la rete è adatta a chiamate e videochiamate. La 16.21 riassume il test con:

- **tre indici da 0 a 100**: rete locale, gestore e Internet;
- un **verdetto** che dice dove sta il problema;
- un **semaforo**: **verde** se il test è OK, **arancio** se c'è qualche riserva, **rosso** se i problemi sono reali.

Indici, verdetto e semaforo finiscono anche nei rapporti PDF e HTML e nello storico.

</div>

<p align="center"><img src="docs/img/01-qualita-rete.png" alt="Qualità rete con tre indici, verdetto e semaforo" width="80%"></p>

### ⚡ Speed test fino alla scala dei 10 Gbit/s

<div align="justify">

Speed test Internet, tra due host in LAN e storico dei risultati. Il tachimetro arriva alla **scala dei 10 Gbit/s**, con i grafici di **ping** e **jitter** per ogni campione. Si esporta in CSV, HTML e PDF.

</div>

<p align="center"><img src="docs/img/04-speed-test-10gbit.png" alt="Speed test sulla scala dei 10 Gbit/s con grafici di ping e jitter" width="85%"></p>

<div align="justify">

*I valori 9412 e 9288 Mbit/s della schermata sono dati di esempio, non una misura reale.*

</div>

### 📶 Wi-Fi: uso dei canali e rilievo

<div align="justify">

Elenco delle reti visibili con segnale, canale, banda, sicurezza e standard. Il **grafico dei canali** mostra l'occupazione su **2,4 GHz, 5 GHz e 6 GHz** e suggerisce il canale meno affollato. Il **rilievo** salva le scansioni per locale o piano e le confronta nel tempo, come in un site survey.

</div>

<p align="center"><img src="docs/img/05-grafico-wifi.png" alt="Grafico Wi-Fi dell'uso dei canali 2,4, 5 e 6 GHz" width="80%"></p>

### ⚠️ Conflitti IP e VLAN visibili

<div align="justify">

- **Conflitti di IP**: trova lo stesso IP usato da MAC diversi. I conflitti già visti restano in elenco con lo stato **OK** (pallino verde) o **nessuna risposta** (pallino rosso), ricontrollato ogni 10 secondi.
- **VLAN visibili**: elenca le VLAN che il PC riesce a vedere, dalle schede di rete, da LLDP/CDP e dai frame 802.1Q, con nome e origine.

</div>

<p align="center"><img src="docs/img/06-conflitti-ip.png" alt="Conflitti IP con stato OK o nessuna risposta" width="90%"></p>
<p align="center"><img src="docs/img/07-vlan-visibili.png" alt="VLAN visibili da questo PC" width="90%"></p>

### 🧮 Calcolatore IP e piano DHCP

<div align="justify">

- **Calcolatore IP**: rete, broadcast, maschera, wildcard, primo e ultimo host, forma binaria, verifica di appartenenza e divisione in sottoreti, con un pulsante «Copia» per ogni valore.
- **Piano del pool DHCP**: la mappa della sottorete a blocchi di 10 indirizzi, con occupati, liberi, gateway e PC, e un pool suggerito nel tratto libero più lungo.
- **Controllo DHCP**: quale server risponde e quali gateway e DNS offre.

</div>

<p align="center"><img src="docs/img/08-calcolatore-ip.png" alt="Calcolatore IP" width="75%"></p>
<p align="center"><img src="docs/img/09-piano-dhcp.png" alt="Piano del pool DHCP a blocchi di 10" width="75%"></p>

### 🔌 Scheda di rete

<div align="justify">

Tutte le schede del PC, anche virtuali e VLAN, con icone grandi come in «Connessioni di rete» di Windows, stato, velocità, tipo e VLAN. Configurazione rapida con preset, anteprima dei comandi, applicazione con conferma UAC e ripristino; finestra **«Proprietà IPv4 (stile Windows)»**.

</div>

<p align="center"><img src="docs/img/10-schede-di-rete.png" alt="Pannello delle schede di rete" width="85%"></p>

### 💻 Terminale SSH, Telnet e seriale

<div align="justify">

Sessioni salvate e organizzate per cliente, schede per **SSH**, **Telnet** e **console seriale**, collegamento diretto dal tasto destro su un dispositivo trovato. Esportazione della sessione in **TXT, HTML e PDF**, con testo identico a quello del terminale.

</div>

<p align="center"><img src="docs/img/11-terminale.png" alt="Terminale e sessioni" width="100%"></p>

### 🩺 Diagnostica

<div align="justify">

Ping continuo con grafico, statistiche e jitter, traceroute (MTR), controlli DNS, porte e HTTP/TLS, DNS e DNSSEC.

</div>

<p align="center"><img src="docs/img/12-diagnostica.png" alt="Diagnostica: ping continuo" width="100%"></p>

### 🧵 Collaudo cavi/link

<div align="justify">

Prova dei cavi e dei collegamenti con misure di throughput e giudizio, organizzata in lavorazioni per cliente, con taratura, soglie, confronto e rapporti.

</div>

<p align="center"><img src="docs/img/13-collaudo-cavi.png" alt="Collaudo cavi/link, modalità Semplice ed Esperto" width="100%"></p>

### 🧰 E anche…

<div align="justify">

- **Modalità Semplice ed Esperto**: all'avvio parte sempre in modalità Semplice.
- **App portable, senza installazione**: networKING sta in un'unica cartella, che si può copiare anche su una chiavetta USB. **Cartella dati portabile**: all'avvio l'app crea, accanto all'eseguibile, la cartella `iSINAPSi-networKING-Dati` con configurazione, rapporti, sessioni e log; se la cartella non è scrivibile usa Documenti. Gli aggiornamenti non la sovrascrivono.
- **Menu a scomparsa** per avere più spazio di lavoro.
- Altri strumenti: **Manutenzione rete**, **Subnet, VLAN e WoL**, **Strumenti di rete**, **Diagnostica avanzata**.

</div>

---

## Rapporti ed esportazioni

<div align="justify">

Esportazione in **CSV**, **HTML** e **PDF** dalle sezioni principali, e in **XML compatibile con nmap** dalla scansione dei dispositivi, per lavorare con gli altri strumenti professionali del settore. Le sessioni si possono salvare e riaprire.

</div>

<p align="center"><img src="docs/img/14-rapporto-pdf.png" alt="Rapporto PDF della qualità rete con gli indici" width="45%"></p>

<div align="justify">

> **Nota sulle immagini.** Tutte le schermate usano **dati di esempio**.

</div>

---

## Requisiti di sistema

<div align="justify">

- **Windows 11 x64** (anche ARM64 in emulazione) oppure **Windows 10 x64** 1607 o successiva.
- Il runtime **.NET 10** è incluso nell'eseguibile.
- All'avvio il programma chiede i diritti di amministratore (un solo avviso UAC). Alcune funzioni, come la cattura dei conflitti IP e delle VLAN, richiedono questi diritti.
- **App portable**: nessuna installazione, un'unica cartella, dati accanto all'eseguibile.

</div>

## Open source e licenza

<div align="justify">

**Open source · GPL-3.0.** Il codice di networKING è rilasciato con licenza **GPL-3.0**. Nasce da anni di script scritti a mano fin dal 2000, e i contributi sono benvenuti: segnalazioni, idee, correzioni e miglioramenti.

</div>

<div align="justify">

Il nome **«iSINAPSi | networKING»** e il logo sono **marchi riservati di Manuele Cesarini overnext** e non sono coperti dalla licenza GPL-3.0.

L'edizione open source non comprende le funzioni di controllo remoto, che restano riservate.

Testi completi: [LICENSE](LICENSE) (GPL-3.0) · [TRADEMARKS.md](TRADEMARKS.md) (marchi) · [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) (componenti di terze parti).

</div>

### Contribuire e CLA

<div align="justify">

**Ogni pull request richiede l'accettazione del [Contributor License Agreement](CLA.md).** Chi contribuisce conserva il diritto d'autore sul proprio codice e concede a Manuele Cesarini overnext una licenza perpetua e irrevocabile per usarlo, modificarlo, concederlo in sublicenza e rilicenziarlo, anche con altre licenze o commercialmente. Si accetta aggiungendo a ogni commit la riga `Signed-off-by: Nome Cognome <email>` (`git commit -s`) oppure scrivendo nella pull request «Ho letto e accetto il CLA in CLA.md.». Istruzioni di compilazione e regole: [CONTRIBUTING.md](CONTRIBUTING.md).

</div>

## Download

<div align="justify">

**Versione portable per Windows x64 (GPL-3.0):** [scarica lo zip della release v0.1.0-alpha16.21-gpl](https://github.com/maloxplay/iSINAPSi-networKING-open/releases/download/v0.1.0-alpha16.21-gpl/iSINAPSi-networKING-0.1.0-alpha16.21-gpl-win-x64-portable.zip) · [pagina della release e SHA-256](https://github.com/maloxplay/iSINAPSi-networKING-open/releases/tag/v0.1.0-alpha16.21-gpl) · [codice sorgente](https://github.com/maloxplay/iSINAPSi-networKING-open). Per compilare da sé la versione portable: [CONTRIBUTING.md](CONTRIBUTING.md).

</div>

---

<div align="justify">

Sviluppo: [CONTRIBUTING.md](CONTRIBUTING.md) · [RIEPILOGO.md](RIEPILOGO.md) · [CHANGELOG](CHANGELOG.md)

</div>

<p align="center"><b>iSINAPSi · developed by Manuele Cesarini overnext</b></p>
