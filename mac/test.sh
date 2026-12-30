#!/bin/bash
# Two copies on one machine: they pair, a stranger is held at the door.
set -e; cd "$(dirname "$0")/.."; T=$(mktemp -d); trap 'pkill -f "deskflip run"' EXIT; exe=${1:?which program}; code=TESTSTESTSTESTSTESTS
$exe selftest
a() { HOME=$T/a DESKFLIP_DIR=$T/a/c $exe "$@"; }; b() { HOME=$T/b DESKFLIP_DIR=$T/b/c $exe "$@"; }
mkdir -p $T/a $T/b
setup() { (printf "$2\n$code\nn\n"; sleep 30) | $1 setup >$T/setup.txt 2>&1 & for i in $(seq 60); do [ -s $T/$1/c/deskflip.ini ] && break; sleep .5; done; sleep 1; pkill -f "deskflip setup" || true; }
setup a Alpha; setup b Beta
sed -i '' 's/^port.*/port = 47901/; s/^peers.*/peers = 127.0.0.1:47902/' $T/a/c/deskflip.ini; sed -i '' 's/^port.*/port = 47902/' $T/b/c/deskflip.ini
[ "$(stat -f %Lp $T/a/c/deskflip.ini)" = 600 ] || { echo "FAIL settings are readable by others"; exit 1; }
(a run >$T/a.txt 2>&1 &); (b run >$T/b.txt 2>&1 &); until_() { for i in $(seq 30); do a status | grep -q "$1" && b status | grep -q "Alpha" && return 0; sleep 1.5; done; return 0; }
until_ "waiting    Beta"; a status; b status; a status | grep -q "waiting    Beta" || { cat $T/setup.txt $T/a.txt $T/b.txt $T/a/c/deskflip.log | head -60; echo "FAIL Beta should be waiting"; exit 1; }
[ "$(a status | grep -o '[0-9]* [0-9]*$')" = "$(b status | grep -o '[0-9]* [0-9]*$')" ] || { echo "FAIL six digits differ"; exit 1; }
a allow Beta; b allow Alpha; until_ "connected  Beta"; a status; a status | grep -q "connected  Beta" || { cat $T/a/c/deskflip.log; echo "FAIL not connected"; exit 1; }
a remove Beta; sleep 6; a status | grep -q "connected" && { echo "FAIL still connected"; exit 1; }
echo "Mac works"
