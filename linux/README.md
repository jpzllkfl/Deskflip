# DeskFlip for Linux

Puts a Linux PC on the same desk as your Windows ones: switch a monitor to it, push the mouse across, type, and copy text, pictures and files both ways.

**It's new.** It has been tested on a real X server against the Windows app, with stand-in monitors. It hasn't been tried on real monitors yet.

| Works | Not yet |
|---|---|
| Switching monitors, brightness and contrast | Being the PC the keyboard is plugged into |
| Keyboard and mouse from a Windows PC, across the gap and back | Wayland (monitors still switch; keyboard and mouse need an X11 session) |
| Text, pictures and files on the clipboard, both ways | Windows or screens over the network |
| Approving, removing and limiting PCs | A settings window |
| Lock, sleep, restart and wake from other PCs | Unlocking, and updating by itself |

## Install

```sh
unzip DeskFlip-linux.zip && cd DeskFlip-linux && ./install.sh
~/.local/bin/deskflip setup
systemctl --user enable --now deskflip
```

Setup asks for a name and the pairing code from DeskFlip's **PCs** page on Windows. Check that both PCs show the same six digits, then allow each one on the other.

If a firewall is on, open TCP and UDP port 47800 to your own network. If a monitor doesn't answer, try `ddcutil detect` and turn on DDC/CI in the monitor's menu.

`deskflip status` shows who's connected, and `deskflip help` lists the rest. Settings are in `~/.config/DeskFlip/deskflip.ini`, and the log is beside them.

## Build

`./build.sh` needs `mono-mcs`. The connection, security and settings code in `src` is the same code Windows uses.
