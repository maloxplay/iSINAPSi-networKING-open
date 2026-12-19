#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# iSINAPSi networKING - build su Linux (anche in GitHub Actions) per Windows x64, Linux x64 e macOS (Intel x64 e Apple Silicon arm64).
# Produce in release/<versione>/: zip portable win-x64, tar.gz portable linux-x64, zip macOS e SHA256SUMS-<versione>.txt.
# Opzionali: SKIP_TESTS=1, SKIP_SSH_TESTS=1 (test SSH live: richiedono sshd locale), WIN_ONLY=1 (solo win-x64), WIN_LINUX_ONLY=1 (win-x64 + linux-x64).
# Trimmer "partial" + single-file compresso: nessun packer (niente UPX); dalla 0.1.0-alpha10-test manifest requireAdministrator.
# iSINAPSi · developed by Manuele Cesarini overnext
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${VERSION:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/ISinapsiNetworking.csproj)}"
REL=release/$VERSION
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 AVALONIA_TELEMETRY_OPTOUT=1
echo "== versione $VERSION"

if [ "${SKIP_TESTS:-0}" != 1 ]; then
  echo "== test del nucleo"; "$DOTNET" run --project tests/CoreTests.csproj -c Release
  echo "== test dell'interfaccia (Avalonia.Headless)"; "$DOTNET" run --project uitests/UiTests.csproj -c Release
  if [ "${SKIP_SSH_TESTS:-0}" != 1 ]; then echo "== test SSH live (OpenSSH locale)"; "$DOTNET" run --project tests/ssh/SshTests.csproj -c Release; fi
fi

echo "== restore per le piattaforme selezionate"
RIDS="win-x64 win-arm64 linux-x64 osx-x64 osx-arm64"
[ "${WIN_LINUX_ONLY:-0}" = 1 ] && RIDS="win-x64 linux-x64"
[ "${WIN_ONLY:-0}" = 1 ] && RIDS="win-x64"
for rid in $RIDS; do "$DOTNET" restore src/ISinapsiNetworking.csproj -r "$rid" >/dev/null; done

echo "== icone, licenze complete di terze parti"
python3 tools/genera_icone.py
tools/genera_licenze_complete.sh

rm -rf publish "$REL" src/bin src/obj/Release && mkdir -p "$REL"
mkzip() {
  local dir="$1" name="$2" out="$3"
  if command -v zip >/dev/null 2>&1; then
    (cd "$dir" && zip -q -9 -X -r "$out" "$name")
  else
    python3 - "$dir" "$name" "$out" <<'PY'
import os, sys, zipfile
base, sub, out = sys.argv[1], sys.argv[2], sys.argv[3]
root_dir = os.path.join(base, sub)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for root, dirs, files in os.walk(root_dir):
        dirs.sort(); files.sort()
        for f in files:
            full = os.path.join(root, f)
            rel = os.path.relpath(full, base)
            st = os.lstat(full)
            zi = zipfile.ZipInfo(rel)
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.create_system = 3
            zi.external_attr = (st.st_mode & 0xFFFF) << 16
            with open(full, "rb") as fp:
                zf.writestr(zi, fp.read())
PY
  fi
}

for rid in $RIDS; do
  if [ "$rid" = "win-x64" ] || [ "$rid" = "win-arm64" ]; then
    echo "== publish $rid"
    "$DOTNET" publish src/ISinapsiNetworking.csproj -c Release -r "$rid" -o "publish/$rid" -p:DebugType=none
    rm -f "publish/$rid"/*.pdb "publish/$rid"/*.dbg
    test -f "publish/$rid/iSINAPSi-networKING.exe"
    T=$(mktemp -d); W="iSINAPSi-networKING-Portable-$VERSION-$rid"; mkdir -p "$T/$W"
    cp "publish/$rid/iSINAPSi-networKING.exe" LICENSE TRADEMARKS.md THIRD-PARTY-NOTICES.txt packaging/LICENZE-TERZE-PARTI-COMPLETE.txt packaging/LEGGIMI.txt "$T/$W/"
    mkzip "$T" "$W" "$PWD/$REL/$W.zip"; rm -rf "$T"
  elif [ "$rid" = "linux-x64" ]; then
    echo "== publish linux-x64 (portable tar.gz)"
    "$DOTNET" publish src/ISinapsiNetworking.csproj -c Release -r linux-x64 -o publish/linux-x64 -p:DebugType=none
    rm -f publish/linux-x64/*.pdb publish/linux-x64/*.dbg
    test -f publish/linux-x64/iSINAPSi-networKING
    chmod +x publish/linux-x64/iSINAPSi-networKING
    T=$(mktemp -d); L="iSINAPSi-networKING-Portable-$VERSION-linux-x64"; mkdir -p "$T/$L"
    cp publish/linux-x64/iSINAPSi-networKING LICENSE TRADEMARKS.md THIRD-PARTY-NOTICES.txt packaging/LICENZE-TERZE-PARTI-COMPLETE.txt packaging/LEGGIMI.txt "$T/$L/"
    chmod +x "$T/$L/iSINAPSi-networKING"
    (cd "$T" && tar -czf "$OLDPWD/$REL/$L.tar.gz" "$L"); rm -rf "$T"
  else
    echo "== publish $rid (.app in zip, non firmato)"
    "$DOTNET" publish src/ISinapsiNetworking.csproj -c Release -r "$rid" -o "publish/$rid" -p:DebugType=none
    rm -rf publish/$rid/*.pdb publish/$rid/*.dbg publish/$rid/*.dSYM
    test -f "publish/$rid/iSINAPSi-networKING"
    tools/pack-macos.sh "$rid" "$PWD/publish/$rid" "$PWD/$REL/iSINAPSi-networKING-Portable-$VERSION-$rid.zip" "$VERSION"
  fi
done

(cd "$REL" && sha256sum iSINAPSi-networKING-Portable-$VERSION-*.zip iSINAPSi-networKING-Portable-$VERSION-*.tar.gz 2>/dev/null | sort > "SHA256SUMS-$VERSION.txt")
ls -la "$REL"; cat "$REL/SHA256SUMS-$VERSION.txt"
