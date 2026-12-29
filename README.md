# DeskFlip

**Use all your Windows PCs as if they were one.** One keyboard, one mouse, and any PC on any monitor. Drag windows and files from one computer to another. It's a small native Windows app that talks directly between your PCs: no account of its own, no cloud service, no extra hardware.

![Desk view: two monitors, one showing each PC, with a third PC's windows below](docs/images/desk-view.png)

**[Download the latest version](https://github.com/jpzllkfl/Deskflip/releases/latest)** (Windows 10 or 11, 64-bit)

<sub>Pictures are from a test setup, so the windows look plainer than on Windows.</sub>

## What it does

- **Switches your monitors for real.** DeskFlip tells each monitor to change to another PC's cable. You see that PC directly, at full resolution and refresh rate, with nothing streamed. Give one PC both monitors, or split them any way you like.
- **Shares one keyboard and mouse.** Push the pointer across the gap between two monitors and you're on the other PC.
- **Moves windows between PCs.** Drag a window across the gap and keep going. It snaps, resizes, minimizes and sits on the taskbar like a local one, while its program keeps running where it was.
- **Moves files between PCs.** Drag them across and drop them on a folder, or on a PC in the dock.
- **Shares the clipboard.** Copy text, pictures or files on one PC and paste on another.
- **Opens apps from any PC.** Start typing in Desk view and pick one from any PC's Start menu.
- **Reaches PCs anywhere with [Tailscale](https://tailscale.com).** Your PCs on the same Tailscale account find each other, with no pairing code and no setup.
- **Updates itself.** One click updates every connected PC.

## Two kinds of PC

| | A PC cabled to your monitors | Any other PC |
|---|---|---|
| Where it is | On your desk | Another room, or anywhere on your tailnet |
| How you see it | Straight down its own cable | Its picture crosses the network |
| Best for | Everything, including games and video | Windows, documents, code, admin work |
| How to use it | Switch a monitor to it | Open its whole screen on a monitor, or just the windows you want |

A PC with no cable to your monitors can only appear by sending its picture, and no software gets around that. DeskFlip sends only what changed. Scrolling is sent as movement instead of new pixels. On a fast link the picture is lossless. On a slow one, busy areas arrive soft and then sharpen.

## Install

You need Windows 10 or 11 on each PC. For monitor switching, each PC also needs its own video cable to each monitor, and **DDC/CI** turned on (with automatic input switching off) in the monitor's own menu.

1. Download `DeskFlip.zip` from [Releases](https://github.com/jpzllkfl/Deskflip/releases/latest) and extract it.
2. Run `Install.cmd` and approve the administrator prompt. The app isn't code-signed, so Windows may warn about an unknown publisher.
3. Answer two questions: what to call this PC, and whether your keyboard is plugged into it.
4. Repeat on each PC.

**Connecting them:** with Tailscale signed in to the same account on each PC, they connect by themselves. Without it, PCs on the same network connect with a pairing code, shown under Settings, PCs on your first one.

To remove it, run `Uninstall.cmd`.

## Using it

**The dock.** Rest the mouse on the top edge of any screen. Click a PC to put it on that monitor. Drop files on a PC to send them to its Downloads folder.

![The dock, with a tile for each PC](docs/images/dock.png)

**Desk view.** Press `Ctrl+Alt+0`. Your monitors are at the top, and every other window and app from every PC is below. Drag anything anywhere. Edges snap to half, corners to a quarter, and the top fills. Hold Shift for thirds.

**Shortcuts**, with `Ctrl+Alt` held:

| Key | Does |
|---|---|
| `1` to `9` | Saved layouts |
| `0` | Desk view |
| `Home` | All screens to the PC with the keyboard |
| `Page Up`, `Page Down` | Next PC on the left or right monitor |
| `Enter` | Send the active window to the other PC's screen, or back |
| Drag with the mouse | Move a window from another PC, from anywhere in it |

![Settings](docs/images/settings.png)

## Limits

- **Lock screens, sign-in screens and administrator prompts on another PC can't be controlled.** Windows keeps normal programs out of them. A PC you want to reach has to be on, awake, signed in and unlocked.
- `Ctrl+Alt+Del` always goes to the PC the keyboard is plugged into.
- Protected video, such as Netflix in some browsers, shows black in a window from another PC.
- Sound stays on the PC that makes it.
- Files are limited to 2 GB per drag by default. `max_file_mb` in the settings file changes it.

## Security

- Everything between PCs is encrypted with AES-256 and authenticated with HMAC-SHA256, using fresh keys for each connection.
- **Paired PCs trust each other completely.** Anyone with your pairing code on your network can control those PCs, so treat it like a password.
- Over Tailscale, DeskFlip accepts only your own account's devices. Shared, tagged and other people's devices are refused. Anyone who gets into your Tailscale account could reach your PCs, so use two-factor sign-in there.
- Updates come only from this repository's releases, and each download is checked against the SHA-256 that GitHub publishes. That protects against a damaged or swapped download. It doesn't protect against someone who can publish releases here. You can turn off automatic updates in Settings.
- DeskFlip never logs keystrokes or clipboard contents. It contacts GitHub to check for updates, and nothing else outside your own PCs.
- Security software may flag it, because sharing a keyboard uses the same Windows feature a keylogger would. All the source is here.
- On a PC your employer owns, check that you're allowed to run it. Clipboard, file and window sharing can each be turned off.

To report a security problem, see [SECURITY.md](SECURITY.md).

## If something's wrong

| Problem | Try |
|---|---|
| A monitor doesn't switch | Turn on DDC/CI in the monitor's menu. Then see Settings, Monitors. |
| A monitor jumps back | Turn off automatic input switching in the monitor's menu. |
| The PCs don't see each other | Check that they run the same version. On a local network, a VPN on either PC may block local traffic. |
| A Tailscale PC doesn't appear | Check that both PCs are signed in to the same account and that neither is a tagged device. |
| Windows bunch up on one screen | The monitor disappears from Windows when it switches away. An HDMI dummy plug fixes that. |

Settings, Monitors, **Copy report** collects what's needed to [open an issue](https://github.com/jpzllkfl/Deskflip/issues). Read it before posting: it includes PC names and monitor serial numbers.

## Building it

There's nothing to install. `build.cmd` uses the C# compiler that's already in Windows, and `build.cmd test` runs the tests too. Running `Install.cmd` from a copy of the source builds and installs it.

[How it works](docs/how-it-works.md) explains the design and what each file does. [CHANGELOG.md](CHANGELOG.md) lists what changed.

**Releasing:** set the version in `src/Update.cs`, add it to `CHANGELOG.md`, then on GitHub open **Actions**, **Build**, **Run workflow**. That builds, tests and publishes it, and checks that an older copy can update itself to it. Installed copies pick it up within hours.

## Licence

No licence has been chosen yet, so all rights are reserved for now.
