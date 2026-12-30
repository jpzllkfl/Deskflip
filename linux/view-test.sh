#!/bin/bash
# Two Linux PCs on one machine: Beta picks a window that's open on Alpha, uses it, resizes it and puts it away, and it stays open on Alpha.
cd "$(dirname "$0")/.."; T=$(mktemp -d); exe=$PWD/out/deskflip.exe; code=TESTSTESTSTESTSTESTS; bad=0; ok() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; bad=1; fi; }
trap 'pkill -f "deskflip.exe run"; pkill -f "Xvfb :9[56]"' EXIT; unset WAYLAND_DISPLAY XDG_SESSION_TYPE XDG_CURRENT_DESKTOP
for n in 95 96; do (Xvfb :$n -screen 0 1400x900x24 >/dev/null 2>&1 &); done; sleep 2; for n in 95 96; do (DISPLAY=:$n openbox >/dev/null 2>&1 &); done; sleep 1
a() { HOME=$T/a DISPLAY=:95 DESKFLIP_DIR=$T/a/c mono $exe "$@"; }; b() { HOME=$T/b DISPLAY=:96 DESKFLIP_DIR=$T/b/c mono $exe "$@"; }; mkdir -p $T/a $T/b
setup() { (printf "$2\n$code\n$3\n"; sleep 30) | $1 setup >$T/setup.txt 2>&1 & for i in $(seq 60); do [ -s $T/$1/c/deskflip.ini ] && break; sleep .5; done; sleep 1; pkill -f "deskflip.exe setup" || true; }
setup a Alpha n; setup b Beta y; sed -i 's/^port.*/port = 47911/; s/^peers.*/peers = 127.0.0.1:47912/' $T/a/c/deskflip.ini; sed -i 's/^port.*/port = 47912/' $T/b/c/deskflip.ini
(DISPLAY=:95 xterm -T "Notes on Alpha" -geometry 80x24+300+200 -bg '#204060' -fg white -e sh -c 'cat > '$T'/typed' &) ; (a run >$T/a.txt 2>&1 &); (b run >$T/b.txt 2>&1 &)
for i in $(seq 30); do a allow Beta >/dev/null; b allow Alpha >/dev/null; sleep 2; b status | grep -q "connected  Alpha" && break; done; b status; sleep 3
shot() { DISPLAY=:$1 import -window root $T/$2.png; }; xb() { DISPLAY=:96 xdotool "$@"; }
xb key ctrl+alt+0; sleep 5; shot 96 pick; ok "Ctrl+Alt+0 opens the list" "DISPLAY=:96 xdotool search --name '^DeskFlip$' >/dev/null"
xb type Notes; sleep 1; shot 96 found; xb key Return; sleep 4; shot 96 here; w=$(DISPLAY=:96 xdotool search --name 'Notes on Alpha' | tail -1); ok "Alpha's window opens on Beta" "[ -n '$w' ]"
xb mousemove --window $w 200 120 click 1; sleep 1; xb type "hello there"; xb key Return; sleep 1.5; ok "typing goes into it: $(cat $T/typed)" "grep -q 'hello there' $T/typed"; shot 96 typed
xb windowsize $w 900 600; sleep 2; shot 95 there; g=$(DISPLAY=:95 xdotool search --name 'Notes on Alpha' getwindowgeometry | grep Geometry); echo "     on Alpha it's now$g"; ok "resizing it here resizes it there" "echo '$g' | grep -qE '8[5-9][0-9]x5[0-9][0-9]|900x600'"
xb key --window $w alt+F4; sleep .5; DISPLAY=:96 xdotool search --name 'Notes on Alpha' windowclose 2>/dev/null; sleep 2; ok "closing it puts it away" "! DISPLAY=:96 xdotool search --name 'Notes on Alpha' >/dev/null 2>&1"; ok "and it's still open on Alpha" "DISPLAY=:95 xdotool search --name 'Notes on Alpha' >/dev/null"
mkdir -p out; cp $T/*.png out/ 2>/dev/null; [ $bad = 0 ] && echo "Windows on Linux work" || { tail -12 $T/a/c/deskflip.log $T/b/c/deskflip.log; cat $T/b.txt | tail -5; exit 1; }
