#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Rete di prova per misurare la scansione (solo sul box di sviluppo, richiede sudo).
# Locale 10.77.0.0/24 (bridge nkbr0, host 10.77.0.1) e remota 10.78.0.0/24 dietro il router r1 (10.77.0.254).
# Host: .10 http:80 · .11 tcp:22 · .12 ICMP bloccato + tcp:445 · .13 ICMP bloccato, nessuna porta (solo ARP)
#       .14 tcp:3389,8080 · .20 nessuna porta · .100-.123 "host Windows": rispondono al ping ma scartano TCP/UDP
#       (firewall che non risponde, porta 445 aperta sui pari) · ritardo 2±1 ms su ogni host · remoti 10.78.0.30 ICMP bloccato + tcp:443 · 10.78.0.31 normale
# uso: rete-di-prova.sh up | down
set -euo pipefail
S="sudo"
down() {
  $S pkill -f "nk-listen" 2>/dev/null || true; sleep 0.3
  for n in h10 h11 h12 h13 h14 h20 r1 h30 h31 $(seq -f 'w%g' 100 123); do $S ip netns del nk-$n 2>/dev/null || true; done
  $S ip link del nkbr0 2>/dev/null || true; $S ip link del nkbr1 2>/dev/null || true
  $S ip route del 10.78.0.0/24 2>/dev/null || true
  $S pkill -f "nk-listen" 2>/dev/null || true
}
listen() { # ns porte...
  local ns=$1; shift
  for p in "$@"; do
    $S ip netns exec nk-$ns python3 -c "
import socket,threading,sys
s=socket.socket(); s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1); s.bind(('0.0.0.0',$p)); s.listen(64)
def h(c):
  try:
    if $p==80 or $p==8080:
      c.recv(1024); c.sendall(b'HTTP/1.0 200 OK\r\nServer: nk-test\r\nContent-Type: text/html\r\n\r\n<title>prova</title>')
    elif $p==22: c.sendall(b'SSH-2.0-OpenSSH_9.6 nk-test\r\n')
  except Exception: pass
  c.close()
while True:
  c,_=s.accept(); threading.Thread(target=h,args=(c,),daemon=True).start()
" nk-listen >/dev/null 2>&1 &
  done
}
host() { # ns br ip/len gw icmp(0|1)
  local ns=$1 br=$2 ip=$3 gw=$4 noicmp=$5
  $S ip netns add nk-$ns
  $S ip link add v-$ns type veth peer name e0 netns nk-$ns
  $S ip link set v-$ns master $br up
  $S ip netns exec nk-$ns ip addr add $ip dev e0
  $S ip netns exec nk-$ns ip link set e0 up
  $S ip netns exec nk-$ns ip link set lo up
  $S ip netns exec nk-$ns ip route add default via $gw
  [ "$noicmp" = 1 ] && $S ip netns exec nk-$ns sysctl -q -w net.ipv4.icmp_echo_ignore_all=1 || true
  $S tc qdisc add dev v-$ns root netem delay 2ms 1ms 2>/dev/null || true
}
winpc() { # ns ip apri445(0|1): firewall che scarta tutto tranne ICMP (e 445 se richiesto)
  host $1 nkbr0 $2/24 10.77.0.1 0
  local keep=""; [ "$3" = 1 ] && keep="  tcp dport 445 accept\n"
  printf "table inet fw {\n chain input {\n  type filter hook input priority 0; policy drop;\n  ct state established,related accept\n  iif lo accept\n  icmp type echo-request accept\n$keep }\n}\n" | $S ip netns exec nk-$1 nft -f -
  [ "$3" = 1 ] && listen $1 445 || true
}
up() {
  down
  $S ip link add nkbr0 type bridge; $S ip addr add 10.77.0.1/24 dev nkbr0; $S ip link set nkbr0 up
  host h10 nkbr0 10.77.0.10/24 10.77.0.1 0; listen h10 80
  host h11 nkbr0 10.77.0.11/24 10.77.0.1 0; listen h11 22
  host h12 nkbr0 10.77.0.12/24 10.77.0.1 1; listen h12 445
  host h13 nkbr0 10.77.0.13/24 10.77.0.1 1
  host h14 nkbr0 10.77.0.14/24 10.77.0.1 0; listen h14 3389 8080
  host h20 nkbr0 10.77.0.20/24 10.77.0.1 0
  for i in $(seq 100 123); do winpc w$i 10.77.0.$i $((i % 2)); done
  # router e subnet remota
  $S ip netns add nk-r1
  $S ip link add v-r1 type veth peer name e0 netns nk-r1; $S ip link set v-r1 master nkbr0 up
  $S ip netns exec nk-r1 ip addr add 10.77.0.254/24 dev e0; $S ip netns exec nk-r1 ip link set e0 up
  $S ip netns exec nk-r1 ip link add nkbr1 type bridge; $S ip netns exec nk-r1 ip addr add 10.78.0.1/24 dev nkbr1; $S ip netns exec nk-r1 ip link set nkbr1 up
  $S ip netns exec nk-r1 sysctl -q -w net.ipv4.ip_forward=1
  for h in h30:10.78.0.30:1 h31:10.78.0.31:0; do IFS=: read n a ni <<<"$h"
    $S ip netns add nk-$n
    $S ip link add v-$n netns nk-r1 type veth peer name e0 netns nk-$n
    $S ip netns exec nk-r1 ip link set v-$n master nkbr1 up
    $S ip netns exec nk-$n ip addr add $a/24 dev e0; $S ip netns exec nk-$n ip link set e0 up; $S ip netns exec nk-$n ip link set lo up
    $S ip netns exec nk-$n ip route add default via 10.78.0.1
    [ "$ni" = 1 ] && $S ip netns exec nk-$n sysctl -q -w net.ipv4.icmp_echo_ignore_all=1 || true
  done
  listen h30 443
  $S ip route add 10.78.0.0/24 via 10.77.0.254
  sleep 1; echo "rete di prova attiva"
}
"$1"
