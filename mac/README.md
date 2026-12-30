# DeskFlip for the Mac

Puts a Mac on the same desk as your Windows PCs: switch a monitor to it, push the mouse across, type, and copy text both ways.

**It's brand new, and nobody has used it on a desk yet.** It's built and tested on GitHub's Mac machines, which have no monitors to switch and don't allow every test.

| Works | Not yet |
|---|---|
| Keyboard and mouse from a Windows PC, across the gap and back | Being the PC the keyboard is plugged into |
| Switching monitors and brightness on Apple Silicon, through [m1ddc](https://github.com/waydabber/m1ddc) | Monitors on Intel Macs, and on the built-in HDMI port of some models |
| Text both ways, and pictures and single files from Windows | Pictures and files from the Mac |
| Approving, removing and limiting PCs | A settings window, and windows or screens over the network |

## Install

1. Unzip `DeskFlip-mac.zip`, open Terminal in that folder and run `./install.sh`. DeskFlip isn't signed by an Apple developer, so if macOS blocks it, run `xattr -dr com.apple.quarantine .` in the folder first.
2. Follow the steps it prints: install m1ddc, run setup with the pairing code from your Windows PC, allow DeskFlip under **Privacy & Security, Accessibility**, and start it.
3. Check that both computers show the same six digits, then allow each one on the other.

After an update macOS may ask for the Accessibility permission again, because the app has no developer signature.

**Keys:** the Windows keyboard's Ctrl works as Command, so Ctrl+C copies on both. The Windows key works as Control, and Alt as Option. To leave them as they are, put `mac_ctrl_is_cmd = no` in `~/.config/DeskFlip/deskflip.ini`.
