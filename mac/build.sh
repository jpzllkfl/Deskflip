#!/bin/sh
# Builds the Mac app for Apple Silicon and Intel. Needs the .NET 8 SDK.
set -e
cd "$(dirname "$0")/.."
mkdir -p out
V=$(sed -n 's/.*Version = "\([0-9.]*\)".*/\1/p' src/Update.cs | head -1)
sed "s/\"VERSION\"/\"$V\"/" lite/Lite.cs > out/Lite.cs
for a in ${1:-arm64 x64}; do
  dotnet publish mac/DeskFlip.csproj -c Release -r osx-$a -o out/mac-$a --nologo -v quiet
  app=out/DeskFlip-$a.app; rm -rf "$app"; mkdir -p "$app/Contents/MacOS"; cp out/mac-$a/deskflip "$app/Contents/MacOS/deskflip"
  sed "s/VERSION/$V/" mac/Info.plist > "$app/Contents/Info.plist"
  # Signed with no identity: enough for it to run, not enough for Apple to vouch for it.
  codesign --force -s - "$app"
done
echo "Built DeskFlip $V for the Mac"
