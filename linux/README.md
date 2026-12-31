# DeskFlip for Linux

Puts a Linux PC on the same desk as your other ones, Linux or Windows: switch a monitor to it, push the mouse across, type, copy text, pictures and files both ways, and use one PC's windows on another.

**It's new.** It has been tested on X11 against the Windows app, and on Wayland on Arch Linux with KDE Plasma 6.8 and Sway, all with stand-in monitors. It hasn't been tried on real monitors yet, or with every desktop.

It runs on **Wayland and X11**, on Arch and what's built on it (CachyOS, EndeavourOS, Manjaro), Debian, Ubuntu and Fedora.

| Works | Not yet |
|---|---|
| Switching monitors, brightness and contrast | Unlocking from another PC |
| Being the PC with the keyboard, or being used from one | Dragging a window across the gap to another PC |
| Text, pictures and files on the clipboard, both ways | |
| Windows and screens from your other PCs, shown here | |
| Its own windows and screens on the others: KDE Plasma on Wayland, or any desktop on X11 | The same from GNOME, Hyprland, Sway and others on Wayland |
| Approving, removing and limiting PCs, and updating by itself | |

## Install

```sh
unzip DeskFlip-linux.zip && cd DeskFlip-linux && ./install.sh
~/.local/bin/deskflip setup
systemctl --user enable --now deskflip
```

Setup asks for a name, the pairing code (one of your PCs shows it in its setup, or on the **PCs** page on Windows), and whether the shared keyboard is plugged into this PC. Check that both PCs show the same six digits, then allow each one on the other.

**On Wayland**, DeskFlip adds a keyboard and mouse of its own through the kernel, and the installer asks for permission to do that. If the shared keyboard is plugged into this PC, KDE Plasma and Hyprland let you push the mouse across the gap. GNOME, Sway and others don't tell programs where the pointer is, so there you change PC with the shortcuts. A Linux PC that's used *from* a Windows one works the same on all of them.

## Use another PC's windows here

Press **Ctrl+Alt+0**, start **DeskFlip** from the menu, or run `deskflip windows`. Type to search, then click a window, or a PC's whole screen. It opens as a normal window: type in it, open its menus, resize it. Closing it only puts it away here, and the program stays open on its own PC.

Both PCs need version 5.5 or newer. After updating, run `systemctl --user restart deskflip` on each. DeskFlip adds itself to the menu, because KDE only gives pictures of windows to programs with a menu entry that asks for them.

If something doesn't work, `deskflip selftest` says what's missing.

If a firewall is on, open TCP and UDP port 47800 to your own network. If a monitor doesn't answer, try `ddcutil detect` and turn on DDC/CI in the monitor's menu.

With the keyboard here, the shortcuts are the same as on Windows: Ctrl+Alt with 1 to 9, Home, Page Up and Page Down.

`deskflip status` shows who's connected, and `deskflip help` lists the rest. 

## Settings

Run `deskflip settings`, or right-click DeskFlip in the menu and choose **Settings**. A page opens in your browser where you allow, limit and remove PCs, switch layouts and change settings. Only this PC can reach it, and only the tab that opened it can use it.

Everything is also in `~/.config/DeskFlip/deskflip.ini`, with the log beside it.

## Build

`./build.sh` needs `mono-mcs`. The connection, security and settings code in `src` is the same code Windows uses.
