# RIEPILOGO — iSINAPSi | networKING (open source edition)

**Versione:** 16.11 (`0.1.0-alpha16.11-test` nel .csproj) · **Licenza:** GPL-3.0-only · **Marchi:** vedi TRADEMARKS.md · **CLA:** CLA.md

## Cos'è
App **portable** per Windows 10/11 x64 (Avalonia, .NET 10), single-file, nessuna installazione: la cartella dati nasce accanto all'eseguibile. Build anche per macOS x64/arm64 (non firmata).

## Funzioni dell'edizione open source
- Scansione dispositivi (Lampo, Rapida, Approfondita, preset), mappa di rete
- Qualità rete con tre indici (rete locale, ISP, Internet), verdetto e semaforo
- Speed test Internet (Cloudflare, LibreSpeed) e LAN fino a 10 Gbit/s, grafici ping e jitter
- Wi-Fi: occupazione canali 2,4/5/6 GHz, site survey
- Conflitti IP, VLAN visibili, calcolatore IP e piano DHCP, Subnet/VLSM, Wake-on-LAN
- Schede di rete (stato, profili IP), diagnostica, manutenzione rete
- **Terminale e sessioni SSH/Telnet/seriale** (chiavi Ed25519 generate localmente)
- Prova cavo/link verso un server iperf3 (host con networKING, router OpenWrt, Raspberry Pi, altro) o «Solo link»
- Modalità Semplice ed Esperta, esportazioni CSV/HTML/PDF e XML compatibile nmap, personalizzazione dei report (logo PNG/JPG)

## Escluso da questa edizione (riservato)
Controllo remoto: SETTING REMOTI, collaudo con il Terminator (schede «Sessione prese», «Report, file e confronto», ricerca mDNS, sottorete di servizio), app Terminatore, avvio RDP/VNC dal menu dei dispositivi.

## Sviluppo
- `./build-check.sh` → OK o errori · `./test.sh` → OK o errori · `./build.sh` → zip portable
- Struttura e regole: CONTRIBUTING.md
- Nuove idee: aprire una issue.
