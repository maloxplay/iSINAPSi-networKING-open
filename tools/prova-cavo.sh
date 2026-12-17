#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Banco di prova del modulo «Collaudo cavi/link» (solo sviluppo, richiede sudo, iperf3 e iproute2/tc).
# Una veth fra il box (10.88.0.1, nkc0) e il namespace nkc-b (10.88.0.2, e0) con «iperf3 -s» VERO (pacchetto iperf3 3.18 da apt)
# e il server NKLAN1 di networKING (CavoProva server). Il kernel del box non ha netem/tbf: il limite di velocità e la perdita si
# simulano con nftables all'ingresso dei due capi della veth (policer «limit rate over» sui byte IP = velocità del filo × 1500/1538, cioè 1538 byte sul
# filo per trama; «numgen random» per la perdita). Simula link a 1 Gbit/s o 100 Mbit/s, perdita e un server di test lento (CPU).
# Le veth riportano sempre 10000 Mbit/s: la velocità negoziata letta dalla scheda viene SIMULATA con speed= (solo banco di prova).
# uso: prova-cavo.sh up | down | scenari <cartella>
set -euo pipefail
cd "$(dirname "$0")/.."
S=sudo; NS="$S ip netns exec nkc-b"
export DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
P=/tmp/cavo-prova/CavoProva
up() {
  down
  $S ip netns add nkc-b
  $S ip link add nkc0 type veth peer name e0 netns nkc-b
  $S ip addr add 10.88.0.1/24 dev nkc0; $S ip link set nkc0 up
  $NS ip addr add 10.88.0.2/24 dev e0; $NS ip link set e0 up; $NS ip link set lo up
  # niente TSO/GSO/GRO: trame da 1500 byte come su un vero cavo (il policer conta trame reali)
  $S ethtool -K nkc0 tso off gso off gro off >/dev/null 2>&1 || true; $NS ethtool -K e0 tso off gso off gro off >/dev/null 2>&1 || true
  $NS iperf3 -s -D --logfile /tmp/nkc-iperf3.log
  $NS env DOTNET_ROOT=$DOTNET_ROOT $P server 5299 K7XMQ4TP > /tmp/nkc-nklan1.log 2>&1 &
  sleep 1
}
down() {
  $S nft delete table netdev nkc 2>/dev/null || true
  $S ip netns pids nkc-b 2>/dev/null | xargs -r $S kill 2>/dev/null || true
  $S ip netns del nkc-b 2>/dev/null || true
  $S ip link del nkc0 2>/dev/null || true
}
shape() { # Mbit/s-del-filo [perdita-per-mille]
  # tarato sul banco: il policer nft lascia passare ~1,25× il valore nominale (1000 → ~950 Mbit/s TCP)
  local kb=$(( $1 * 97529 / 1000 )) loss=${2:-0} lr=""
  [ "$loss" != 0 ] && lr="numgen random mod 1000 < $loss drop"
  # filtri sull'ingresso (hook netdev ingress) di ciascun capo: lo scarto avviene in ricezione come su un cavo vero, senza
  # restituire errori (EPERM) a chi trasmette come farebbe un filtro in uscita.
  local t='table netdev nkc {\n chain i { type filter hook ingress device %s priority 0; %s\n  limit rate over %d kbytes/second burst 256 kbytes drop\n }\n}\n'
  $NS nft delete table netdev nkc 2>/dev/null || true; $S nft delete table netdev nkc 2>/dev/null || true
  printf "$t" e0 "$lr" $kb | $NS nft -f -
  printf "$t" nkc0 "$lr" $kb | $S nft -f -
}
run() { # nome args...
  local n=$1; shift
  echo "=================== $n"; $P cavo "$OUT" "$n" nic=nkc0 "$@" | sed -n '/^ESITO/,$p' || true
}
scenari() {
  OUT=$1; mkdir -p "$OUT"
  ( cd tools/cavo-prova && dotnet build -c Release -o /tmp/cavo-prova >/dev/null )
  up
  shape 1000;      run 01-cat6-1g-pulito-iperf3    host=10.88.0.2 term=2 cat=2 speed=1000 len=42 model="Raspberry Pi 4 (banco: iperf3 3.18 in netns)"
  shape 1000;      run 02-cat6-1g-pc-nklan1        host=10.88.0.2 port=5299 term=0 token=K7XMQ4TP cat=2 speed=1000 model="host networKING (banco)"
  shape 100;       run 03-cat6-negoziato-100m      host=10.88.0.2 term=1 cat=2 speed=100 model="OpenWrt (banco)"
  shape 100;       run 04-cat5-100m                host=10.88.0.2 term=3 cat=0 speed=100
  shape 1000 10;   run 05-cat6-1g-perdita-1pc      host=10.88.0.2 term=3 cat=2 speed=1000
  shape 400;       run 06-openwrt-cpu-lenta        host=10.88.0.2 term=1 cat=1 speed=1000 model="GL.iNet GL-AR300M (simulato: 400 Mbit/s)"
  shape 1000;      run 07-solo-link-ping-lungo     host=10.88.0.2 term=4 cat=2 speed=1000 linksecs=20
  shape 1000 20;   run 08-solo-link-caduta-perdita host=10.88.0.2 term=4 cat=2 speed=1000 linksecs=20 flap=8
  # taratura: catena limitata a ~600 Mbit/s (es. server di test lento); i cavi sono giudicati rispetto a questo tetto
  shape 600;       run 09-taratura-catena-600      host=10.88.0.2 port=5299 term=0 token=K7XMQ4TP cat=2 speed=1000 cal=1 calout=$OUT/taratura.txt label="Taratura T1" model="host networKING (banco)"
  shape 600;       run 10-cavo-con-taratura-ok     host=10.88.0.2 port=5299 term=0 token=K7XMQ4TP cat=2 speed=1000 basefile=$OUT/taratura.txt
  shape 450;       run 11-cavo-con-taratura-lento  host=10.88.0.2 port=5299 term=0 token=K7XMQ4TP cat=2 speed=1000 basefile=$OUT/taratura.txt
  shape 600;       run 12-cavo-senza-taratura      host=10.88.0.2 port=5299 term=0 token=K7XMQ4TP cat=2 speed=1000
  down
}
case "${1:-}" in up) up ;; down) down ;; scenari) scenari "${2:-/tmp/cavo-scenari}" ;; *) echo "uso: $0 up|down|scenari <cartella>"; exit 2 ;; esac
