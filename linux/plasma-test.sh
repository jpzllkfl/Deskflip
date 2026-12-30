#!/bin/bash
# Two KDE PCs without any Windows: Beta picks a window that's open on Alpha, types in it, opens its menu, resizes it and puts it away.
# Alpha's KWin runs inside sway, so what DeskFlip types there through the kernel really arrives. Beta's has no input devices; a helper plays the person.
cd "$(dirname "$0")/.."; exe=$PWD/out/deskflip.exe; bad=0; ok() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; bad=1; fi; }; T=/tmp/two; mkdir -p $T; chmod 777 $T; id tester >/dev/null 2>&1 || useradd -m tester; chmod 644 $exe; chmod 666 /dev/uinput; chmod 666 /dev/dri/* 2>/dev/null; R=$(ls /dev/dri/renderD* 2>/dev/null | head -1)
export LIBSEAT_BACKEND=seatd SEATD_VTBOUND=0; mkdir -m 755 -p $T/sway; pgrep seatd >/dev/null || (seatd -u root >/dev/null 2>&1 &); sleep 1
printf 'output HEADLESS-1 resolution 1280x720 position 0,0\ninput * accel_profile flat\ndefault_border none\nfocus_follows_mouse no\nxwayland disable\nfor_window [app_id=".*"] fullscreen enable\n' > $T/sway.conf
XDG_RUNTIME_DIR=$T/sway WLR_BACKENDS=headless,libinput WLR_RENDERER=gles2 WLR_RENDERER_ALLOW_SOFTWARE=1 WLR_RENDER_DRM_DEVICE=$R WLR_LIBINPUT_NO_DEVICES=1 sway -c $T/sway.conf >$T/sway.log 2>&1 & for i in $(seq 40); do [ -S $T/sway/wayland-1 ] && break; sleep .25; done; chmod 777 $T/sway/wayland-1
xml=/usr/share/plasma-wayland-protocols/fake-input.xml; wayland-scanner client-header $xml /tmp/fake-input.h && wayland-scanner private-code $xml /tmp/fake-input.c && gcc -I/tmp -o /tmp/nudge linux/test/nudge.c /tmp/fake-input.c -lwayland-client; chmod 755 /tmp/nudge
echo 'first line' > $T/notes.txt; chmod 666 $T/notes.txt; code=TESTSTESTSTESTSTESTS
cat > $T/in.sh <<C
#!/bin/bash
# Inside each KWin: note how to reach it, then stay. A real Plasma sets XDG_CURRENT_DESKTOP itself.
env | grep -E '^(DISPLAY|XAUTHORITY|WAYLAND_DISPLAY|DBUS_SESSION_BUS_ADDRESS|XDG_RUNTIME_DIR|HOME|DESKFLIP_DIR|LIBGL_ALWAYS_SOFTWARE)=' | sed 's/^/export /; s/=\(.*\)/="\1"/' > $T/\$1.env; echo 'export XDG_CURRENT_DESKTOP=KDE XDG_SESSION_TYPE=wayland' >> $T/\$1.env; chmod 666 $T/\$1.env; sleep 600
C
cat > $T/pc.sh <<C
#!/bin/bash
export XDG_RUNTIME_DIR=$T/\$1-run HOME=$T/\$1-home DESKFLIP_DIR=$T/\$1-home/conf LIBGL_ALWAYS_SOFTWARE=1; mkdir -p -m 700 \$XDG_RUNTIME_DIR \$HOME \$DESKFLIP_DIR; unset DISPLAY SWAYSOCK
if [ \$1 = a ]; then exec dbus-run-session kwin_wayland --wayland-display $T/sway/wayland-1 --socket kde-a --width 1280 --height 720 --xwayland --no-lockscreen "bash $T/in.sh a"
else unset WAYLAND_DISPLAY; export KWIN_WAYLAND_NO_PERMISSION_CHECKS=1 KWIN_SCREENSHOT_NO_PERMISSION_CHECKS=1; exec dbus-run-session kwin_wayland --virtual --socket kde-b --width 1600 --height 900 --xwayland --no-lockscreen "bash $T/in.sh b"; fi
C
chmod 755 $T/*.sh; for n in a b; do su tester -c "bash $T/pc.sh $n" >$T/$n-kwin.log 2>&1 & done
for n in a b; do for i in $(seq 60); do [ -s $T/$n.env ] && break; sleep .5; done; echo "$n: $(tr '\n' ' ' < $T/$n.env | cut -c1-300)"; done; [ -s $T/a.env ] && [ -s $T/b.env ] || { tail -20 $T/*-kwin.log $T/sway.log; echo "FAIL KWin didn't start"; exit 1; }
on() { local n=$1; shift; su tester -c ". $T/$n.env; cd $T; $*"; }; df() { local n=$1; shift; on $n "mono $exe $*"; }
setup() { on $1 "(printf '$2\n$code\nn\n'; sleep 25) | mono $exe setup" >$T/$1-setup.txt 2>&1 & for i in $(seq 60); do [ -s $T/$1-home/conf/deskflip.ini ] && break; sleep .5; done; sleep 1; pkill -f "deskflip.exe setup"; [ -s $T/$1-home/conf/deskflip.ini ] || { echo "setup $1:"; tail -n 12 $T/$1-setup.txt; }; }
echo "== a"; on a "timeout 5 xdotool getmouselocation; echo x \$?; timeout 5 xrandr --query | head -4; echo xrandr \$?; timeout 5 kscreen-doctor -o | head -5; echo kscreen \$?; timeout 5 gdbus call --session --dest org.kde.KWin --object-path /Scripting --method org.kde.kwin.Scripting.isScriptLoaded x; echo dbus \$?"
grep -v "^$" $T/a-kwin.log | tail -n 20; swayl=$(tail -n 8 $T/sway.log); echo "$swayl"
echo "== b"; on b "timeout 5 xrandr --query | head -4; timeout 5 gdbus call --session --dest org.kde.KWin --object-path /KWin --method org.kde.KWin.supportInformation" | sed 's/\\n/\n/g' | grep -iE "^(KWin version|Qt|Compositing|OpenGL|GL|Compos|Platform|Scene|Driver|Render)" | head -20
P=$(pgrep -f "socket kde-b" | tail -1); pgrep -af "socket kde-b"; P=$(pgrep -x kwin_wayland | tail -1); (timeout 60 gdb -p $P -batch -ex "handle SIGPIPE nostop noprint" -ex continue -ex "bt 25" >$T/gdb.txt 2>&1 &); sleep 15; on b "DESKFLIP_SHOOT='$T/try.png 1600 900' timeout 40 mono $exe selftest"; sleep 5; grep -vE "^\[New|^warning|debuginfo" $T/gdb.txt | tail -n 40 | cut -c1-220
pkill -u tester; pkill sway; exit 1
