#!/bin/sh
# Installs DeskFlip for the person running this.
set -e
cd "$(dirname "$0")"
a=x64; [ "$(uname -m)" = arm64 ] && a=arm64
[ -d "DeskFlip-$a.app" ] || cd ../out
mkdir -p ~/Applications ~/Library/LaunchAgents
launchctl unload ~/Library/LaunchAgents/deskflip.plist 2>/dev/null || true
rm -rf ~/Applications/DeskFlip.app; cp -R "DeskFlip-$a.app" ~/Applications/DeskFlip.app
cat > ~/Library/LaunchAgents/deskflip.plist <<P
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict><key>Label</key><string>deskflip</string><key>ProgramArguments</key><array><string>$HOME/Applications/DeskFlip.app/Contents/MacOS/deskflip</string><string>run</string></array><key>RunAtLoad</key><true/><key>KeepAlive</key><true/></dict></plist>
P
echo "Installed in your Applications folder. Next:"
command -v m1ddc >/dev/null || echo "  brew install m1ddc        (talks to the monitors)"
echo "  ~/Applications/DeskFlip.app/Contents/MacOS/deskflip setup"
echo "  Turn DeskFlip on in System Settings, Privacy & Security, Accessibility"
echo "  launchctl load -w ~/Library/LaunchAgents/deskflip.plist"
