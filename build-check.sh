#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# iSINAPSi · developed by Manuele Cesarini overnext
# Stampa solo "OK", oppure al massimo 20 righe di errore. Il log completo va in build.log (ignorato da git).
set -uo pipefail
cd "$(dirname "$0")"
LOGFILE="build.log"
: > "$LOGFILE"
FAIL=0
run() { # run <descrizione> <comando...>
  local d="$1"; shift
  local out rc
  out=$("$@" 2>&1); rc=$?
  { echo "=== $d (rc=$rc)"; echo "$out"; } >> "$LOGFILE"
  if [ $rc -ne 0 ]; then
    FAIL=1
    echo "--- errore: $d"
    local e
    e=$(echo "$out" | grep -iE 'error|errore|fail|fallit|FAILED|Traceback|^E ' | grep -v -iE '0 failed|failed: 0|failures=0' | tail -n 8)
    if [ -n "$e" ]; then echo "$e"; else echo "$out" | tail -n 5; fi
  fi
}
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
# Compila (Release) app senza toccare release/ né publish/.
# Il pacchetto completo (zip win-x64/macOS) si fa con ./build.sh, che però CANCELLA e rigenera release/<versione>/:
# prima di lanciarlo, se serve, copia release/<versione>/ altrove.
run "build app" "$DOTNET" build src/ISinapsiNetworking.csproj -c Release --nologo -v q
[ "$FAIL" = 0 ] && echo OK
exit $FAIL
