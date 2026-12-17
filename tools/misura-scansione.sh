#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# uso: misura-scansione.sh <dll> <range> <rapida|lampo|approfondita> [NK_ARP] — richiede tools/rete-di-prova.sh up
dll=$1 range=$2 mode=$3 arp=${4:-}
sudo ip neigh flush dev nkbr0 2>/dev/null; sudo ip netns exec nk-r1 ip neigh flush all 2>/dev/null
out=$(sudo env NK_ARP="$arp" NK_ARP_MS="${NK_ARP_MS:-}" DOTNET_CLI_TELEMETRY_OPTOUT=1 HOME=/tmp/nk-roothome $HOME/.dotnet/dotnet "$dll" --prova-scansione "$range" "$mode" 2>&1)
dur=$(echo "$out" | grep -o 'durata [0-9.]* s' ); hosts=$(echo "$out" | grep -E '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+ ' | awk '{print $1}' | sort -t. -k4 -n | tr '\n' ' ')
printf '%-28s %-10s %-9s %-14s %s\n' "$range" "$mode" "${arp:-nessuno}" "$dur" "$hosts"
[ -n "$VERBOSE" ] && echo "$out"
true
