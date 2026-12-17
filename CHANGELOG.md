# Changelog

## 0.1.0-alpha16.18-gpl — 17/12/2026 (open source edition, GPL-3.0)
- Nuovo modulo **TVCC · telecamere, NVR e DVR** (ONVIF e RTSP): scoperta ARP + MAC/OUI, stato esplicito di ONVIF/RTSP/HTTP, anteprima video (LibVLCSharp / istantanee), generatore configurazioni per VLC, go2rtc, Frigate, Home Assistant, ffmpeg e NVR, credenziali salvate cifrate AES-256-GCM nella cartella dati portatile, rapporti CSV/HTML/PDF.
- Scanner di rete: scoperta ARP condivisa, selettore reti locali in tempo reale (cambio Wi-Fi/Ethernet aggiornato senza riavviare), avviso Client/AP Isolation su Wi-Fi.
- SpeedTest e Qualità rete: impostazioni richiudibili all'avvio, tachimetro e grafici sempre interi senza tagli, schede di rete attive sempre in cima.
- Suggerimenti (tooltip) in italiano chiaro sui pulsanti principali e origine della suite iSINAPSi (Sigillo, PG) in Informazioni e README.
- Pacchetto portable **Linux x64** (`.tar.gz`) accanto a **Windows x64** (`.zip`).

## 16.11 — open source edition (GPL-3.0)
- Prima pubblicazione del codice con licenza GPL-3.0-only, storia ripulita.
- Esclusi i moduli riservati di controllo remoto (SETTING REMOTI, collaudo con Terminator, app Terminatore, RDP/VNC).
- Il terminale SSH/Telnet/seriale resta; generatore di chiavi Ed25519 spostato in `SshKeys`.
- Prova cavo/link: altro capo generico (server iperf3 o host con networKING), scheda «Soglie» nella sezione.
- Logo dei report: solo PNG/JPG (rimossa la dipendenza Svg.Skia/Svg.Custom, licenza MS-PL non compatibile con la GPL).
- Solo versione portable: rimosso l'installer.
- Nessuna accettazione obbligatoria al primo avvio: la licenza è in «Informazioni».
