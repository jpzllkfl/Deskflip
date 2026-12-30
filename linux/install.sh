#!/bin/sh
# Installs DeskFlip for the person running this. Asks for sudo only to add missing packages and monitor access.
set -e
cd "$(dirname "$0")"
[ "$(id -u)" = 0 ] && { echo "Run this as yourself, not with sudo."; exit 1; }
need=""
for p in mono xclip ddcutil xrandr; do command -v $p >/dev/null || need="$need $p"; done
if [ -n "$need" ]; then
  echo "Missing:$need"
  if command -v apt-get >/dev/null; then sudo apt-get install -y mono-runtime libmono-system-core4.0-cil libmono-system-drawing4.0-cil libmono-system-security4.0-cil libxtst6 xclip ddcutil x11-xserver-utils
  elif command -v dnf >/dev/null; then sudo dnf install -y mono-core libXtst xclip ddcutil xrandr
  elif command -v pacman >/dev/null; then sudo pacman -S --needed mono libxtst xclip ddcutil xorg-xrandr
  else echo "Install those with your package manager, then run this again."; exit 1; fi
fi
if ! getent group i2c >/dev/null || ! id -nG | grep -qw i2c; then
  echo "Letting you control monitors (the i2c group)..."
  sudo groupadd -f i2c; sudo usermod -aG i2c "$USER"; echo i2c-dev | sudo tee /etc/modules-load.d/i2c-dev.conf >/dev/null; sudo modprobe i2c-dev || true
  echo 'KERNEL=="i2c-[0-9]*", GROUP="i2c", MODE="0660"' | sudo tee /etc/udev/rules.d/60-deskflip-i2c.rules >/dev/null; sudo udevadm control --reload; sudo udevadm trigger --subsystem-match=i2c-dev || true
  again=1
fi
[ -f deskflip.exe ] || { [ -f ../out/deskflip.exe ] || ./build.sh; }
exe=deskflip.exe; [ -f $exe ] || exe=../out/deskflip.exe
mkdir -p ~/.local/share/deskflip ~/.local/bin ~/.config/systemd/user
cp $exe ~/.local/share/deskflip/deskflip.exe
printf '#!/bin/sh\nexec mono "$HOME/.local/share/deskflip/deskflip.exe" "$@"\n' > ~/.local/bin/deskflip; chmod +x ~/.local/bin/deskflip
cp deskflip.service ~/.config/systemd/user/; systemctl --user daemon-reload || true
echo "Installed. "
[ -n "$again" ] && echo "Sign out and back in first, so the monitor access takes effect."
echo "Then run: ~/.local/bin/deskflip setup"
