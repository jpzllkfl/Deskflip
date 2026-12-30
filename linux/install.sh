#!/bin/sh
# Installs DeskFlip for the person running this. Asks for sudo only to add missing packages and monitor access.
set -e
cd "$(dirname "$0")"
[ "$(id -u)" = 0 ] && { echo "Run this as yourself, not with sudo."; exit 1; }
need=""; clip=xclip; way=""; { [ "$XDG_SESSION_TYPE" = wayland ] || [ -n "$WAYLAND_DISPLAY" ]; } && { way=1; clip=wl-copy; }
for p in mono $clip ddcutil xrandr ${way:+Xwayland}; do command -v $p >/dev/null || need="$need $p"; done
ldconfig -p 2>/dev/null | grep -q libgdiplus || need="$need libgdiplus"
if [ -n "$need" ]; then
  echo "Missing:$need"
  if command -v apt-get >/dev/null; then sudo apt-get install -y mono-runtime libmono-system-core4.0-cil libmono-system-drawing4.0-cil libmono-system-security4.0-cil libgdiplus fonts-dejavu-core libxtst6 xclip wl-clipboard ddcutil x11-xserver-utils ${way:+xwayland}
  elif command -v dnf >/dev/null; then sudo dnf install -y mono-core libgdiplus dejavu-sans-fonts libXtst xclip wl-clipboard ddcutil xrandr ${way:+xorg-x11-server-Xwayland}
  elif command -v pacman >/dev/null; then sudo pacman -S --needed mono libgdiplus ttf-dejavu libxtst xclip wl-clipboard ddcutil xorg-xrandr ${way:+xorg-xwayland}
  else echo "Install those with your package manager, then run this again."; exit 1; fi
fi
if ! getent group i2c >/dev/null || ! id -nG | grep -qw i2c; then
  echo "Letting you control monitors (the i2c group)..."
  sudo groupadd -f i2c; sudo usermod -aG i2c "$USER"; echo i2c-dev | sudo tee /etc/modules-load.d/i2c-dev.conf >/dev/null; sudo modprobe i2c-dev || true
  echo 'KERNEL=="i2c-[0-9]*", GROUP="i2c", MODE="0660"' | sudo tee /etc/udev/rules.d/60-deskflip-i2c.rules >/dev/null; sudo udevadm control --reload || true; sudo udevadm trigger --subsystem-match=i2c-dev || true
  again=1
fi
if [ -n "$way" ]; then
  # On Wayland a program types and moves the pointer through the kernel. These rules let whoever is signed in at this PC do that.
  rules='KERNEL=="uinput", SUBSYSTEM=="misc", TAG+="uaccess", OPTIONS+="static_node=uinput"'
  printf 'Is the keyboard you want to share plugged into this PC? (y/n) '; read -r here || here=n
  case "$here" in [yY]*)
    echo "To send your typing to the other PCs, DeskFlip has to read the keyboard. This lets every program you run do that, as on X11."
    rules="$rules
SUBSYSTEM==\"input\", KERNEL==\"event*\", TAG+=\"uaccess\"";; esac
  if [ "$(cat /etc/udev/rules.d/70-deskflip-input.rules 2>/dev/null)" != "$rules" ]; then
    echo "Letting DeskFlip use the keyboard and mouse..."
    echo "$rules" | sudo tee /etc/udev/rules.d/70-deskflip-input.rules >/dev/null; echo uinput | sudo tee /etc/modules-load.d/deskflip-uinput.conf >/dev/null; sudo modprobe uinput || true
    sudo udevadm control --reload || true; sudo udevadm trigger --name-match=uinput || true; sudo udevadm trigger --subsystem-match=input || true
  fi
fi
[ -f deskflip.exe ] || { [ -f ../out/deskflip.exe ] || ./build.sh; }
exe=deskflip.exe; [ -f $exe ] || exe=../out/deskflip.exe
mkdir -p ~/.local/share/deskflip ~/.local/bin ~/.config/systemd/user
cp $exe ~/.local/share/deskflip/deskflip.exe
printf '#!/bin/sh\nexec mono "$HOME/.local/share/deskflip/deskflip.exe" "$@"\n' > ~/.local/bin/deskflip; chmod +x ~/.local/bin/deskflip
cp deskflip.service ~/.config/systemd/user/; systemctl --user daemon-reload || true
echo "Installed. "
[ -z "$again" ] || echo "Sign out and back in first, so the monitor access takes effect."
echo "Then run: ~/.local/bin/deskflip setup"
