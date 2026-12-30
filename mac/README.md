# DeskFlip for the Mac

Puts a Mac on the same desk as your Windows PCs: switch a monitor to it, push the mouse across, type, and copy both ways.

**It's brand new, and nobody has used it on a desk yet.** It's built and tested on GitHub's Mac machines, which have no monitors to switch and don't allow every test.

| Works | Not yet |
|---|---|
| Being the PC with the keyboard, or being used from one | Windows from another PC, shown here |
| Switching monitors and brightness on Apple Silicon, through [m1ddc](https://github.com/waydabber/m1ddc) | Monitors on Intel Macs, and on the built-in HDMI port of some models |
| Text, pictures and files on the clipboard, both ways | Unlocking from another PC |
| Its windows and screens on your Windows PCs | A settings window |
| Approving, removing and limiting PCs, and `deskflip update` | Updating by itself, because macOS makes you allow each new version again |

## Install

1. Unzip `DeskFlip-mac.zip`, open Terminal in that folder and run `./install.sh`. DeskFlip isn't signed by an Apple developer, so if macOS blocks it, run `xattr -dr com.apple.quarantine .` in the folder first.
2. Follow the steps it prints: install m1ddc, run setup with the pairing code from your Windows PC, allow DeskFlip under **Privacy & Security, Accessibility**, and start it.
3. Check that both computers show the same six digits, then allow each one on the other.

To show its windows on another PC, also allow it under **Screen Recording**. After an update macOS may ask for these permissions again, because the app has no developer signature.

**Keys with the keyboard here:** Command does Ctrl's job on the Windows PCs. The shortcuts are Control and Option with 1 to 9, Home, Page Up and Page Down.

**Keys from a Windows keyboard:** the Windows keyboard's Ctrl works as Command, so Ctrl+C copies on both. The Windows key works as Control, and Alt as Option. To leave them as they are, put `mac_ctrl_is_cmd = no` in `~/.config/DeskFlip/deskflip.ini`.
