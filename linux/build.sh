#!/bin/sh
# Builds DeskFlip for Linux from the shared sources. Needs mono-mcs (Debian, Ubuntu) or mono-devel (Fedora).
set -e
cd "$(dirname "$0")/.."
mkdir -p out
V=$(sed -n 's/.*Version = "\([0-9.]*\)".*/\1/p' src/Update.cs)
sed "s/\"VERSION\"/\"$V\"/" lite/Lite.cs > out/Lite.cs
mcs -unsafe -d:LINUX -langversion:5 -out:out/deskflip.exe -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Security.dll out/Lite.cs lite/Host.cs lite/Lend.cs lite/Fresh.cs lite/Page.cs src/Pixels.cs linux/Linux.cs linux/Wayland.cs linux/Plasma.cs linux/View.cs src/Layout.cs src/Rules.cs src/Config.cs src/Link.cs src/Trust.cs src/Tail.cs src/Monitors.cs
rm out/Lite.cs
echo "Built out/deskflip.exe, version $V"
