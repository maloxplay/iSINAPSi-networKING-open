#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Crea un .app macOS non firmato e lo mette in uno zip portable, con istruzioni Gatekeeper.
set -euo pipefail
# uso: pack-macos.sh <rid> <publish-dir> <output-zip> <version>
RID=$1
PUB=$2
ZIP=$3
VERSION=$4
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
STAGE=$(mktemp -d)
APP="$STAGE/iSINAPSi networKING.app"
EXE="iSINAPSi-networKING"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>it</string>
  <key>CFBundleDisplayName</key><string>iSINAPSi | networKING</string>
  <key>CFBundleExecutable</key><string>${EXE}</string>
  <key>CFBundleIconFile</key><string>app</string>
  <key>CFBundleIdentifier</key><string>eu.isinapsi.networking</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleName</key><string>iSINAPSi | networKING</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>${VERSION}</string>
  <key>CFBundleVersion</key><string>${VERSION}</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.developer-tools</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSHumanReadableCopyright</key><string>© 2026 iSINAPSi - developed by Manuele Cesarini overnext</string>
</dict>
</plist>
PLIST
cp "$PUB/$EXE" "$APP/Contents/MacOS/$EXE"
chmod +x "$APP/Contents/MacOS/$EXE"
cp "$ROOT/src/assets/app.icns" "$APP/Contents/Resources/app.icns"
# documenti accanto all'app nello zip
cp "$ROOT/LICENSE" "$ROOT/TRADEMARKS.md" "$ROOT/THIRD-PARTY-NOTICES.txt" "$ROOT/packaging/LICENZE-TERZE-PARTI-COMPLETE.txt" "$STAGE/"
ARCH=Intel
[ "$RID" = osx-arm64 ] && ARCH="Apple Silicon (arm64)"
[ "$RID" = osx-x64 ] && ARCH="Intel (x64)"
cat > "$STAGE/LEGGIMI-macOS.txt" <<TXT
iSINAPSi™ networKING™ ${VERSION} — versione portable per macOS ${ARCH}
iSINAPSi · developed by Manuele Cesarini overnext

Questa copia non è firmata né notarizzata da Apple: al primo avvio macOS può
bloccarla. Lo sblocco si fa una sola volta, con la password di accesso del Mac.

PRIMO AVVIO — Metodo A (consigliato)
1. Tasto destro (o Control + clic) su «Primo-Avvio-macOS.command» → «Apri».
2. Confermare «Apri» e inserire una volta la password del Mac.
   Lo script rimuove la quarantena del download, applica una firma locale e
   avvia l'app.

PRIMO AVVIO — Metodo B (se macOS Sequoia blocca anche il file .command)
Aprire Terminale e incollare questa riga (zip estratto in Download):

  cd ~/Downloads && APP=\$(find . -maxdepth 3 -iname "iSINAPSi*networKING.app" -type d | head -n 1) && sudo xattr -cr "\$APP" && codesign --force --deep --sign - "\$APP" && open "\$APP"

Se compare ancora un avviso: Impostazioni di Sistema → Privacy e sicurezza →
«Apri comunque». Prima dello sblocco è consigliato verificare l'impronta SHA-256
del file zip in SHA256SUMS-${VERSION}.txt.

I dati (sessioni, known_hosts, esportazioni, registri) vanno nella cartella
«iSINAPSi-networKING-Dati» accanto all'app, come nella versione portable Windows.
Le password e le passphrase restano nel Portachiavi di macOS, non nei file.

Funzioni disponibili senza privilegi: consultazione delle interfacce di rete,
risoluzione ARP (arp -an), elenco delle porte seriali /dev/cu.*, informazioni
sulla rete Wi-Fi associata se il sistema le espone, terminale SSH/Telnet,
diagnostica, speed test, strumenti, esportazioni.

Non disponibili in questa versione (richiedono l'amministratore, messaggio
chiaro nell'interfaccia): modifica della scheda di rete, svuota ARP, reset dello
stack, modifica di /etc/hosts, regole del firewall, elenco dei profili Wi-Fi
salvati, svuota cache DNS.

Al primo avvio l'app chiede due accettazioni distinte e obbligatorie: la licenza
d'uso (con esclusione di garanzia e limitazione di responsabilità) e
l'approvazione specifica delle clausole ai sensi degli artt. 1341-1342 c.c.

Include backend Wi-Fi nativo macOS (system_profiler / networksetup), Strumenti di sistema macOS e anteprima comandi networksetup.
Con l'aiuto e la collaborazione di Simone Gubinelli.
TXT
cat > "$STAGE/Primo-Avvio-macOS.command" <<'CMD'
#!/bin/bash
# iSINAPSi | networKING — sblocco primo avvio macOS
set -e
DIR="$(cd "$(dirname "$0")" && pwd)"
APP="$(find "$DIR" -maxdepth 1 -iname "iSINAPSi*networKING.app" -type d | head -n 1)"
clear 2>/dev/null || true
echo "=================================================="
echo " iSINAPSi | networKING — Sblocco primo avvio macOS"
echo "=================================================="
echo
if [ -z "$APP" ]; then
  echo "App non trovata accanto a questo file. Estrarre lo zip completo e riprovare."
  read -r -p "Premi Invio per chiudere..." _; exit 1
fi
echo "macOS chiederà UNA SOLA VOLTA la password di accesso del Mac per"
echo "rimuovere la quarantena del download e applicare una firma locale."
echo
sudo xattr -cr "$APP"
codesign --force --deep --sign - "$APP"
open "$APP"
echo
echo "Fatto! D'ora in poi puoi aprire $(basename "$APP") direttamente con un doppio clic."
echo
read -r -p "Premi Invio per chiudere..." _
CMD
chmod +x "$STAGE/Primo-Avvio-macOS.command"
rm -f "$ZIP"
if command -v zip >/dev/null 2>&1; then
  (cd "$STAGE" && zip -q -9 -X -r -y "$ZIP" .)
else
  python3 - "$STAGE" "$ZIP" <<'PY'
import os, sys, zipfile
stage, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for root, dirs, files in os.walk(stage):
        dirs.sort(); files.sort()
        for f in files:
            full = os.path.join(root, f)
            rel = os.path.relpath(full, stage)
            st = os.lstat(full)
            zi = zipfile.ZipInfo(rel)
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.create_system = 3
            zi.external_attr = (st.st_mode & 0xFFFF) << 16
            with open(full, "rb") as fp:
                zf.writestr(zi, fp.read())
PY
fi
rm -rf "$STAGE"
echo "creato $ZIP"
