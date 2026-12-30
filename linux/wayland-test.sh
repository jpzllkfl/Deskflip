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
grep -E "motion|button|axis|sym" /tmp/wev.txt | tail -14
ok "the pointer went to 200,150" "grep -qE 'x, y: 200\.[0-9]+, 150\.' /tmp/wev.txt"; ok "and to 640,360" "grep -qE 'x, y: 640\.[0-9]+, 360\.' /tmp/wev.txt"; ok "a click arrived" "grep -q 'button: 272' /tmp/wev.txt"; ok "typing arrived, capitals and all" "grep -q \"utf8: 'h'\" /tmp/wev.txt && grep -q \"utf8: 'i'\" /tmp/wev.txt && grep -q \"utf8: '!'\" /tmp/wev.txt"
echo "--- KWin"; pkill wev; before=$(ls $XDG_RUNTIME_DIR)
cat > /tmp/kde.sh <<'C'
export QT_QPA_PLATFORM=wayland KDE_FULL_SESSION=true KDE_SESSION_VERSION=6 XDG_CURRENT_DESKTOP=KDE
KWIN_COMPOSE=Q kwin_wayland --wayland-display $WAYLAND_DISPLAY --socket kde-0 --width 1280 --height 720 --no-lockscreen >/tmp/kwin.log 2>&1 &
for i in $(seq 40); do [ -S $XDG_RUNTIME_DIR/kde-0 ] && break; sleep .25; done; sleep 3; swaymsg fullscreen enable >/dev/null; sleep 1; unset SWAYSOCK; export WAYLAND_DISPLAY=kde-0
gdbus call --session --dest org.kde.KWin --object-path /KWin --method org.kde.KWin.supportInformation 2>/dev/null | head -c 160; echo; kscreen-doctor -j 2>&1 | head -c 400 | tr '\n' ' '; echo
DESKFLIP_ACT="to 640 360;wait 300;edge;clip" mono $1 selftest; r=$?; tail -5 $DESKFLIP_DIR/deskflip.log; [ $r = 0 ] || tail -15 /tmp/kwin.log; exit $r
C
dbus-run-session bash /tmp/kde.sh $exe; ok "Plasma" "[ $? = 0 ]"
pkill sway; [ $bad = 0 ] && echo "Wayland passed" || { echo FAILED; tail -15 /tmp/sway.log; exit 1; }
