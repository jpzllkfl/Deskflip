#!/bin/bash
# Two KDE PCs without any Windows: Beta picks a window that's open on Alpha, types in it, opens its menu, resizes it and puts it away.
# Neither KWin can have input devices here, so a helper plays the person at Beta, and carries what DeskFlip types on Alpha from the kernel to Alpha's KWin.
cd "$(dirname "$0")/.."; exe=$PWD/out/deskflip.exe; bad=0; ok() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; bad=1; fi; }; T=/tmp/two; mkdir -p $T; chmod 777 $T; id tester >/dev/null 2>&1 || useradd -m tester; chmod 644 $exe; chmod 666 /dev/uinput
chmod 666 /dev/dri/* 2>/dev/null; pkill -f 'deskflip.exe'; (while sleep .1; do chmod a+rw /dev/input/event* 2>/dev/null; done) & loose=$!
xml=/usr/share/plasma-wayland-protocols/fake-input.xml; wayland-scanner client-header $xml /tmp/fake-input.h && wayland-scanner private-code $xml /tmp/fake-input.c && gcc -I/tmp -o /tmp/nudge linux/test/nudge.c /tmp/fake-input.c -lwayland-client -lm; chmod 755 /tmp/nudge
echo 'first line' > $T/notes.txt; chmod 666 $T/notes.txt; code=TESTSTESTSTESTSTESTS
cat > $T/in.sh <<C
#!/bin/bash
# Inside each KWin: note how to reach it, then stay. A real Plasma sets XDG_CURRENT_DESKTOP itself.
env | grep -E '^(DISPLAY|XAUTHORITY|WAYLAND_DISPLAY|DBUS_SESSION_BUS_ADDRESS|XDG_RUNTIME_DIR|HOME|DESKFLIP_DIR|LIBGL_ALWAYS_SOFTWARE)=' | sed 's/^/export /; s/=\(.*\)/="\1"/' > $T/\$1.env; echo 'export XDG_CURRENT_DESKTOP=KDE XDG_SESSION_TYPE=wayland' >> $T/\$1.env; chmod 666 $T/\$1.env; sleep 600
C
cat > $T/pc.sh <<C
#!/bin/bash
export XDG_RUNTIME_DIR=$T/\$1-run HOME=$T/\$1-home DESKFLIP_DIR=$T/\$1-home/conf LIBGL_ALWAYS_SOFTWARE=1 QT_LOGGING_RULES='kwin_xwl*=true;kwin_xwayland*=true'; mkdir -p -m 700 \$XDG_RUNTIME_DIR \$HOME \$DESKFLIP_DIR; unset DISPLAY SWAYSOCK
unset WAYLAND_DISPLAY; export KWIN_WAYLAND_NO_PERMISSION_CHECKS=1; [ \$1 = a ] || export KWIN_SCREENSHOT_NO_PERMISSION_CHECKS=1      # Alpha asks properly
exec dbus-run-session kwin_wayland --virtual --socket kde-\$1 --width \$2 --height \$3 --xwayland --no-lockscreen "bash $T/in.sh \$1"
C
chmod 755 $T/*.sh; su tester -c "bash $T/pc.sh a 1280 720" >$T/a-kwin.log 2>&1 & su tester -c "bash $T/pc.sh b 1600 900" >$T/b-kwin.log 2>&1 &
for n in a b; do for i in $(seq 60); do [ -s $T/$n.env ] && break; sleep .5; done; echo "$n: $(tr '\n' ' ' < $T/$n.env | cut -c1-300)"; done; [ -s $T/a.env ] && [ -s $T/b.env ] || { tail -20 $T/*-kwin.log; echo "FAIL KWin didn't start"; exit 1; }
on() { local n=$1; shift; su tester -c ". $T/$n.env; cd $T; $*"; }; df() { local n=$1; shift; on $n "timeout 15 mono $exe $*"; }
on b "timeout 8 xdotool getmouselocation"; echo "xdotool: $?"; ps -eo pid,user,stat,wchan:20,args | grep -i "xwayl\|kwin" | grep -v grep | cut -c1-250; ls -la /tmp/.X11-unix; for n in a b; do tail -n 25 $T/$n-kwin.log; done; P=$(pgrep -x Xwayland | head -1); [ -n "$P" ] && gdb -p $P -batch -ex "bt 15" 2>/dev/null | tail -16 | cut -c1-200
[ -z "$PEEK" ] || exit 1
setup() { on $1 "(printf '$2\n$code\nn\n'; sleep 25) | mono $exe setup" >$T/$1-setup.txt 2>&1 & for i in $(seq 60); do [ -s $T/$1-home/conf/deskflip.ini ] && break; sleep .5; done; sleep 1; pkill -f "deskflip.exe setup"; [ -s $T/$1-home/conf/deskflip.ini ] || { echo "setup $1:"; tail -n 12 $T/$1-setup.txt; }; }
setup a Alpha; setup b Beta; sed -i 's/^port.*/port = 47911/; s/^peers.*/peers = 127.0.0.1:47912/' $T/a-home/conf/deskflip.ini; sed -i 's/^port.*/port = 47912/' $T/b-home/conf/deskflip.ini
on a "/tmp/nudge bridge 1280 720" >$T/bridge.txt 2>&1 &
on a "QT_QPA_PLATFORM=wayland featherpad --standalone $T/notes.txt" >$T/pad.txt 2>&1 & sleep 4; for n in a b; do on $n "mono $exe run" >$T/$n.txt 2>&1 & done
for i in $(seq 30); do df a allow Beta >/dev/null; df b allow Alpha >/dev/null; sleep 2; df b status | grep -q "connected  Alpha" && break; done; df a status; df b status; sleep 3
shot() { DESKFLIP_SHOOT="$T/$1.png 1600 900" ; on b "DESKFLIP_SHOOT='$DESKFLIP_SHOOT' timeout 30 mono $exe selftest"; [ -s $T/$1.png ] && { echo "PICTURE $1"; magick $T/$1.png -resize 50% -quality 60 jpg:- | base64 -w 200 | sed 's/^/@/'; }; }
nudge() { on b "timeout 20 /tmp/nudge $*"; }; xb() { on b "timeout 10 xdotool $*" 2>/dev/null; }; find() { xb search --onlyvisible --name "'$1'" | tail -1; }
df b windows >/dev/null; sleep 5; shot pick; ok "the picker opens" "[ -n '$(find '^DeskFlip$')' ]"
nudge 10 10 key 49 key 24 key 20 key 18; sleep 1; nudge 10 10 key 28; sleep 4; w=$(find '(Alpha)'); ok "Alpha's window opens on Beta: $(xb getwindowname $w)" "[ -n '$w' ]"
at() { eval "$(xb getwindowgeometry --shell $w | grep -E '^(X|Y|WIDTH|HEIGHT)=')"; }; at; echo "     it's at $X,$Y, $WIDTH x $HEIGHT"; shot here
nudge $((X+200)) $((Y+HEIGHT/2)) click key 57 key 35 key 23; sleep 1; nudge $((X+200)) $((Y+HEIGHT/2)) hold 29 key 31 let 29; sleep 2; ok "typing goes into it and it saves: $(tr '\n' '|' < $T/notes.txt)" "grep -q 'hi' $T/notes.txt"
nudge $((X+20)) $((Y+12)) click; sleep 2; shot menu; n=$(on b "timeout 10 xwininfo -root -tree" 2>/dev/null | grep -c deskflip); echo "     $n DeskFlip windows on Beta"; ok "its menu opens beside it" "[ $n -ge 2 ]"; nudge $((X+20)) $((Y+12)) key 1; sleep 1
xb windowsize $w 1000 640; sleep 3; at; shot big; ok "it takes the new size: $WIDTH x $HEIGHT" "[ \"$WIDTH $HEIGHT\" = \"1000 640\" ]"; grep -i "size\|picture" $T/a-home/conf/deskflip.log | tail -3
on b "timeout 10 wmctrl -i -c $w"; sleep 2; ok "closing it puts it away" "[ -z '$(find '(Alpha)')' ]"; ok "and it's still open on Alpha" "pgrep featherpad >/dev/null"
[ $bad = 0 ] && echo "Windows between KDE PCs work" || { for n in a b; do echo "== $n"; tail -25 $T/$n-home/conf/deskflip.log; tail -n 12 $T/$n-kwin.log; tail -n 12 $T/$n.txt; done; tail -5 $T/pad.txt $T/bridge.txt; }
pkill -u tester; kill $loose; exit $bad
