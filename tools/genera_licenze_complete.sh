#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-only
# Raccoglie i testi completi delle licenze e delle note di terze parti dai pacchetti NuGet usati (cache locale) in
# packaging/LICENZE-TERZE-PARTI-COMPLETE.txt. Da rieseguire a ogni aggiornamento dei pacchetti.
set -e
N=${NUGET_PACKAGES:-$HOME/.nuget/packages}
OUT="$(dirname "$0")/../packaging/LICENZE-TERZE-PARTI-COMPLETE.txt"
sec() { printf '\n\n================================================================================\n%s\n================================================================================\n\n' "$1" >> "$OUT"; cat "$2" >> "$OUT"; }
echo "iSINAPSi networKING - testi completi delle licenze di terze parti (generato $(date +%Y-%m-%d))" > "$OUT"
sec ".NET runtime 10.0.15 - LICENSE" "$N/microsoft.netcore.app.runtime.win-x64/10.0.15/LICENSE.TXT"
sec ".NET runtime 10.0.15 - THIRD-PARTY-NOTICES" "$N/microsoft.netcore.app.runtime.win-x64/10.0.15/THIRD-PARTY-NOTICES.TXT"
sec "ANGLE (Avalonia.Angle.Windows.Natives 2.1.27548.20260419) - LICENSE" "$(ls $N/avalonia.angle.windows.natives/*/LICENSE | head -1)"
sec "SkiaSharp 3.119.4 - LICENSE" "$N/skiasharp/3.119.4/LICENSE.txt"
sec "SkiaSharp.NativeAssets.Win32 3.119.4 - THIRD-PARTY-NOTICES" "$N/skiasharp.nativeassets.win32/3.119.4/THIRD-PARTY-NOTICES.txt"
sec "HarfBuzzSharp 8.3.1.3 - LICENSE" "$N/harfbuzzsharp/8.3.1.3/LICENSE.txt"
[ -f "$N/ssh.net/2026.0.1/LICENSE.md" ] && sec "SSH.NET 2026.0.1 - LICENSE" "$N/ssh.net/2026.0.1/LICENSE.md"
sec "System.Security.Cryptography.Pkcs 10.0.15 - THIRD-PARTY-NOTICES" "$N/system.security.cryptography.pkcs/10.0.15/THIRD-PARTY-NOTICES.TXT"
sec "Caratteri DejaVu 2.37 (DejaVu Sans, Sans Bold, Sans Mono) - licenza" "$(dirname "$0")/../src/assets/fonts/LICENZA-DejaVu.txt"
printf '\n\nPDFsharp 6.2.4 e PDFsharp-MigraDoc 6.2.4 (empira, https://github.com/empira/PDFsharp): licenza MIT (espressione SPDX "MIT" nel pacchetto NuGet, %s). Testo MIT in THIRD-PARTY-NOTICES.txt. Le versioni dalla 6.5.0 sono AGPL-3.0 e NON sono usate.\n' "$(grep -o '<copyright>[^<]*' $N/pdfsharp/6.2.4/*.nuspec | sed 's/<copyright>//')" >> "$OUT"
for p in avalonia/12.2.0 avalonia.controls.datagrid/12.1.2 bouncycastle.cryptography/2.7.0 microcom.runtime/0.11.7 tmds.dbus.protocol/0.94.1 system.io.ports/10.0.15 system.management/10.0.15 system.codedom/10.0.15 microsoft.extensions.logging.abstractions/8.0.3 microsoft.extensions.dependencyinjection.abstractions/8.0.2; do
  f=$(ls "$N/$p" | grep -i -m1 '^license' || true)
  if [ -n "$f" ]; then sec "$p - $f" "$N/$p/$f"; else printf '\n\n%s: licenza MIT (espressione SPDX nel pacchetto NuGet); testo MIT in THIRD-PARTY-NOTICES.txt. Copyright: %s\n' "$p" "$(grep -o '<copyright>[^<]*' $N/$p/*.nuspec | sed 's/<copyright>//')" >> "$OUT"; fi
done
echo "ok $OUT ($(wc -c < "$OUT") byte)"
