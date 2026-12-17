#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-only
# Immagini di esempio dell'interfaccia: build con simbolo MOCKUP (dati inventati) eseguita su Linux sotto Xvfb.
# NB: è l'interfaccia Avalonia resa su Linux (font DejaVu al posto di Segoe UI); il prodotto rilasciato è solo Windows.
set -e
mkdir -p "$(dirname "$0")/../mockup"
cd "$(dirname "$0")/.."
DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"; export DOTNET_ROOT=$(dirname "$DOTNET") AVALONIA_TELEMETRY_OPTOUT=1
D=${DISPLAY_MOCK:-:78}
pgrep -f "Xvfb $D" >/dev/null || (Xvfb $D -screen 0 1760x1040x24 >/dev/null 2>&1 & sleep 2)
"$DOTNET" build src/ISinapsiNetworking.csproj -c Release -p:DefineConstants=MOCKUP -p:IntermediateOutputPath=obj/mockup/ -o /tmp/nk-mock >/dev/null
rm -rf /tmp/nk-mock/iSINAPSi-networKING-Dati
shot() { # $1 pagina  $2 file  $3 azione xdotool facoltativa
  DISPLAY=$D NK_PAGE=$1 /tmp/nk-mock/iSINAPSi-networKING & P=$!
  sleep 9
  if [ -n "$3" ]; then eval "$3"; sleep 1.5; fi
  python3 -c "from PIL import ImageGrab; ImageGrab.grab(xdisplay='$D').crop((30,30,1730,1010)).save('mockup/$2')"
  DISPLAY=$D xdotool keyup alt 2>/dev/null || true
  kill $P; wait $P 2>/dev/null || true
}
shot dispositivi 01-dispositivi.png
shot dispositivi 02-menu-tasto-destro.png "DISPLAY=$D xdotool mousemove 640 400 click 3"
shot terminale 03-terminale.png
shot scheda 04-scheda-di-rete.png
shot scheda-disattivata 13-scheda-disattivata.png
shot scheda-avviso 14-avviso-disattivazione.png
shot scheda 15-tastiera-focus.png "DISPLAY=$D xdotool mousemove 578 628 click 1; sleep 0.5; DISPLAY=$D xdotool key Tab; sleep 0.3; DISPLAY=$D xdotool keydown alt; sleep 0.5"
shot scansione 09-scansione-rapida-approfondita.png
python3 -c "from PIL import Image; im=Image.open('mockup/09-scansione-rapida-approfondita.png').crop((200,60,1700,330)); im.save('mockup/10-barra-scansione.png')"
shot preset 11-preset-scansione.png "DISPLAY=$D xdotool mousemove 1117 150 click 1"
shot opzioni 12-opzioni-scansione.png "DISPLAY=$D xdotool mousemove 1285 150 click 1"
shot diagnostica 05-ping-continuo.png
shot mtr 06-traceroute-mtr.png
shot strumenti 07-subnet-vlsm-wol.png
shot info 08-informazioni.png
shot speedtest 16-speedtest-internet.png
shot speedtest-lan 17-speedtest-lan.png
shot manutenzione 18-manutenzione-rete.png
shot info-timbro 19-timbro-tecnico.png
shot vlan 20-calcolatore-vlan.png
shot dnssec 21-dns-dnssec.png
shot export 22-apri-file-cartella.png
ls -la mockup
