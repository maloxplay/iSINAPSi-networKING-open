#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# iSINAPSi · developed by Manuele Cesarini overnext
# Stampa solo "OK", oppure al massimo 20 righe di errore. Il log completo va in test.log (ignorato da git).
set -uo pipefail
cd "$(dirname "$0")"
LOGFILE="test.log"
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
# Test del nucleo, dell'interfaccia (Avalonia.Headless) e SSH live (OpenSSH locale). SKIP_SSH_TESTS=1 per saltare gli SSH.
run "test nucleo" "$DOTNET" run --project tests/CoreTests.csproj -c Release
run "test interfaccia" "$DOTNET" run --project uitests/UiTests.csproj -c Release
if [ "${SKIP_SSH_TESTS:-0}" != 1 ]; then run "test SSH live" "$DOTNET" run --project tests/ssh/SshTests.csproj -c Release; fi
[ "$FAIL" = 0 ] && echo OK
exit $FAIL
