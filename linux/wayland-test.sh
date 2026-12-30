#!/bin/bash
# Runs inside an Arch container with the kernel's own input devices: a real Wayland desktop (sway), and Plasma's KWin inside that.
cd "$(dirname "$0")/.."; exe=$PWD/out/deskflip.exe; bad=0; export XDG_RUNTIME_DIR=/tmp/run HOME=/tmp/home DESKFLIP_DIR=/tmp/df XDG_SESSION_TYPE=wayland LIBSEAT_BACKEND=seatd SEATD_VTBOUND=0; mkdir -p -m 700 $XDG_RUNTIME_DIR $HOME $DESKFLIP_DIR
ok() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; bad=1; fi; }
seatd -u root >/tmp/seatd.log 2>&1 & sleep 1
cat > /tmp/sway.conf <<'C'
output HEADLESS-1 resolution 1280x720 position 0,0
input * accel_profile flat
default_border none
focus_follows_mouse no
C
WLR_BACKENDS=headless,libinput WLR_RENDERER=pixman WLR_LIBINPUT_NO_DEVICES=1 sway -c /tmp/sway.conf >/tmp/sway.log 2>&1 &
for i in $(seq 40); do export SWAYSOCK=$(ls $XDG_RUNTIME_DIR/sway-ipc.*.sock 2>/dev/null | head -1); [ -n "$SWAYSOCK" ] && break; sleep .25; done; export WAYLAND_DISPLAY=$(ls $XDG_RUNTIME_DIR | grep -E '^wayland-[0-9]+$' | head -1); echo "sway on $WAYLAND_DISPLAY"; [ -n "$SWAYSOCK" ] || { tail -20 /tmp/sway.log; echo "FAIL sway didn't start"; exit 1; }
swaymsg -r -t get_outputs | head -c 300 | tr '\n' ' '; echo
stdbuf -oL wev > /tmp/wev.txt 2>&1 & sleep 1.5; swaymsg fullscreen enable >/dev/null; sleep .5
echo "--- sway"; DESKFLIP_ACT="to 200 150;wait 200;to 640 360;wait 200;to 1279 719;wait 200;click;wait 100;wheel 120;wait 100;scan 23,17,^02;wait 300;clip;watch" mono $exe selftest; ok "all of that went through" "[ $? = 0 ]"
grep -E "motion|button|axis|sym" /tmp/wev.txt | grep -v sym | tail -14
ok "the pointer went to 200,150" "grep -qE 'x, y: (199|200)\.[0-9]+, (149|150)\.' /tmp/wev.txt"; ok "and to 640,360" "grep -qE 'x, y: (639|640)\.[0-9]+, (359|360)\.' /tmp/wev.txt"; ok "a click arrived" "grep -q 'button: 272' /tmp/wev.txt"; ok "typing arrived, capitals and all" "grep -q \"utf8: 'h'\" /tmp/wev.txt && grep -q \"utf8: 'i'\" /tmp/wev.txt && grep -q \"utf8: '!'\" /tmp/wev.txt"
echo "--- KWin"; pkill wev; before=$(ls $XDG_RUNTIME_DIR)
X=$(ls /usr/share/plasma-wayland-protocols/fake-input.xml); wayland-scanner client-header $X /tmp/fake-input.h && wayland-scanner private-code $X /tmp/fake-input.c && gcc -I/tmp -o /tmp/nudge linux/test/nudge.c /tmp/fake-input.c -lwayland-client -lm || echo "FAIL the nudger didn't build"
cat > /tmp/kde.sh <<'C'
export KWIN_WAYLAND_NO_PERMISSION_CHECKS=1 LIBGL_ALWAYS_SOFTWARE=1; unset SWAYSOCK WAYLAND_DISPLAY
kwin_wayland --virtual --socket kde-0 --width 1280 --height 720 --output-count 2 --no-lockscreen >/tmp/kwin.log 2>&1 &
for i in $(seq 60); do [ -S $XDG_RUNTIME_DIR/kde-0 ] && break; sleep .25; done; sleep 3; export WAYLAND_DISPLAY=kde-0 XDG_CURRENT_DESKTOP=KDE
kscreen-doctor -j 2>&1 | tr -d ' \n' | grep -oE '"(connected|enabled|name|pos|scale|size|rotation)":("[^"]*"|[^,{]*|{[^}]*})' | tr '\n' ' ' | cut -c1-500; echo
(sleep 6; for p in '400 300' '900 500' '300 250' '0 200'; do /tmp/nudge $p; echo "     nudged to $p: $?"; sleep .5; done) &
DESKFLIP_ACT="edge;clip" timeout 60 mono $1 selftest; r=$?; tail -5 $DESKFLIP_DIR/deskflip.log; [ $r = 0 ] || tail -15 /tmp/kwin.log; kill %1; exit $r
C
useradd -m tester 2>/dev/null; mkdir -m 700 /tmp/rt /tmp/dfk; chown tester /tmp/rt /tmp/dfk; chmod 666 /dev/uinput; (while sleep .1; do chmod a+rw /dev/input/event* 2>/dev/null; done) & chmod 644 $exe; rm -f /tmp/kwin.log
timeout -s KILL 90 su tester -c "XDG_RUNTIME_DIR=/tmp/rt DESKFLIP_DIR=/tmp/dfk XDG_SESSION_TYPE=wayland dbus-run-session bash /tmp/kde.sh $exe"; ok "Plasma" "[ $? = 0 ]"
kill %3 2>/dev/null; pkill sway; [ $bad = 0 ] && echo "Wayland passed" || { echo FAILED; tail -15 /tmp/sway.log; exit 1; }
