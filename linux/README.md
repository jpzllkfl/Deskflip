# DeskFlip for Linux

Puts a Linux PC on the same desk as your Windows ones: switch a monitor to it, push the mouse across, type, and copy text, pictures and files both ways.

**It's new.** It has been tested on X11 against the Windows app, and on Wayland on Arch Linux with KDE Plasma 6.8 and Sway, all with stand-in monitors. It hasn't been tried on real monitors yet, or with every desktop.

It runs on **Wayland and X11**, on Arch and what's built on it (CachyOS, EndeavourOS, Manjaro), Debian, Ubuntu and Fedora.

| Works | Not yet |
|---|---|
| Switching monitors, brightness and contrast | A settings window |
| Being the PC with the keyboard, or being used from one | Windows from another PC, shown here |
| Text, pictures and files on the clipboard, both ways | Unlocking from another PC |
| Its windows and screens on your Windows PCs, on X11 | The same on Wayland |
| Approving, removing and limiting PCs, and updating by itself | |

## Install

```sh
unzip DeskFlip-linux.zip && cd DeskFlip-linux && ./install.sh
~/.local/bin/deskflip setup
systemctl --user enable --now deskflip
```

Setup asks for a name, the pairing code from DeskFlip's **PCs** page on Windows, and whether the shared keyboard is plugged into this PC. Check that both PCs show the same six digits, then allow each one on the other.

**On Wayland**, DeskFlip adds a keyboard and mouse of its own through the kernel, and the installer asks for permission to do that. If the shared keyboard is plugged into this PC, KDE Plasma and Hyprland let you push the mouse across the gap. GNOME, Sway and others don't tell programs where the pointer is, so there you change PC with the shortcuts. A Linux PC that's used *from* a Windows one works the same on all of them.

If something doesn't work, `deskflip selftest` says what's missing.

If a firewall is on, open TCP and UDP port 47800 to your own network. If a monitor doesn't answer, try `ddcutil detect` and turn on DDC/CI in the monitor's menu.

With the keyboard here, the shortcuts are the same as on Windows: Ctrl+Alt with 1 to 9, Home, Page Up and Page Down.

`deskflip status` shows who's connected, and `deskflip help` lists the rest. Settings are in `~/.config/DeskFlip/deskflip.ini`, and the log is beside them.

## Build

`./build.sh` needs `mono-mcs`. The connection, security and settings code in `src` is the same code Windows uses.
