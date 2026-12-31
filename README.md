# DeskFlip

**Use all your Windows PCs as if they were one.** One keyboard, one mouse, and any PC on any monitor. Drag windows and files from one computer to another. It's a small native Windows app that talks directly between your PCs: no account of its own, no cloud service, no extra hardware.

![DeskFlip's window: two monitors, each lit in the colour of the PC it shows](docs/images/screens.png)

![Desk view: two monitors, one showing each PC, with a third PC's windows below](docs/images/desk-view.png)

**[Download the latest version](https://github.com/jpzllkfl/Deskflip/releases/latest)** (Windows 10 or 11, 64-bit). There are early versions for [Linux](linux/README.md) and [Mac](mac/README.md) too.

<sub>Pictures are from a test setup, so the windows look plainer than on Windows.</sub>

## What it does

- **Switches your monitors for real.** DeskFlip tells each monitor to change to another PC's cable. You see that PC directly, at full resolution and refresh rate, with nothing streamed. Give one PC both monitors, or split them any way you like.
- **Shares one keyboard and mouse.** Push the pointer across the gap between two monitors and you're on the other PC.
- **Moves windows between PCs.** Drag a window across the gap and keep going. It snaps, resizes, minimizes and sits on the taskbar like a local one, while its program keeps running where it was.
- **Opens links where you want them.** Click a browser window, then a link on any PC, and it opens in that window.
- **Moves files between PCs.** Drag them across and drop them on a folder, on a PC in the dock, or straight into another PC's window, such as a chat in its browser.
- **Shares the clipboard.** Copy text, pictures or files on one PC and paste on another. Copies go straight to the PCs you're using with this one. Password managers are skipped.
- **Plays another PC's sound here**, if you want it to, and lends it your microphone, webcam or game controller.
- **Opens apps from any PC.** Start typing in Desk view and pick one from any PC's Start menu.
- **Reaches PCs anywhere with [Tailscale](https://tailscale.com).** Your PCs on the same Tailscale account find each other, with no pairing code and no setup.
- **Finds a file on any PC**, keeps a **clipboard history** across them, and dims every monitor with one slider.
- **Does things by itself:** layouts by time of day or by program, and programs that always open on the screen you like.
- **Shows every PC's notifications** in one list.
- **Answers to your phone**, your voice, scripts and Stream Deck. The phone page is also a touchpad and keyboard.
- **Layouts bring their programs along**, open and in place, even after a restart.
- **Throws windows.** Flick one toward another screen and let go.
- **Finds anything**: a window, program, file or something you copied, on any PC, from one box.
- **Calls follow you.** Your microphone and speakers connect when a call starts on another PC, and one key mutes them all.
- **Updates itself**, on every connected PC, and goes back a version if you don't like it.

## Two kinds of PC

| | A PC cabled to your monitors | Any other PC |
|---|---|---|
| Where it is | On your desk | Another room, or anywhere on your tailnet |
| How you see it | Straight down its own cable | Its picture crosses the network |
| Best for | Everything, including games and video | Windows, documents, code, admin work |
| How to use it | Switch a monitor to it | Open its whole screen on a monitor, or just the windows you want |

A PC with no cable to your monitors can only appear by sending its picture, and no software gets around that. DeskFlip sends only what changed. Scrolling is sent as movement instead of new pixels. On a fast link the picture is lossless. On a slow one, busy areas arrive soft and then sharpen. Moving pictures are sent as video while they move.

## Install

You need Windows 10 or 11 on each PC. For monitor switching, each PC also needs its own video cable to each monitor, and **DDC/CI** turned on (with automatic input switching off) in the monitor's own menu.

1. Download `DeskFlip.zip` from [Releases](https://github.com/jpzllkfl/Deskflip/releases/latest) and extract it.
2. Run `Install.cmd` and approve the administrator prompt. The app isn't code-signed, so Windows may warn about an unknown publisher.
3. Answer two questions: what to call this PC, and whether your keyboard is plugged into it.
4. Repeat on each PC.

**Connecting them:** with Tailscale signed in to the same account on each PC, they connect by themselves. Without it, PCs on the same network connect with a pairing code, shown on the PCs page of your first one. Either way, the first time a PC connects you're asked to allow it. Check that both PCs show the same six digits. Allowing it on one PC covers the others that are connected.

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
| `End` | Ctrl+Alt+Del on the PC you're using |
| `V` | Clipboard history |
| `N` | Notifications from your PCs |
| `F` | Find a window, program, file or copied text on any PC |
| `` ` `` | Hold it to see the other PC's screen |
| `M` | Mute every microphone on every PC, or unmute them |
| `S` | Copy a picture of this screen |
| `O` | Open the link you copied on the other PC |
| `Space` | Say what you want, like "dim the screens" |
| `Enter` | Send the active window to the other PC's screen, or back |
| Drag with the mouse | Move a window from another PC, from anywhere in it |

![Settings](docs/images/settings.png)

## What each PC may do

Click a PC on the PCs page to limit it. For example, your work PC can share your keyboard and screens without being able to read what you copy at home. Each PC decides for itself what others may do to it, so set limits on the PC you want to protect.

![One PC's page, with a switch for each thing it may do](docs/images/pcs.png)

**Remove** cuts a PC off from this one and every other PC that's connected at the time. A PC that's off then needs it removed there too. When a far PC is using this one, a card in the corner says so and lets you disconnect it.

**When it may connect** is on the same page: any time, weekdays from 8 to 6, evenings and weekends, only on this network, or ask every time. Someone visiting can be let in for an hour from the prompt itself.

## Controls and automation

**Controls** has brightness, contrast, and lock, sleep, restart and shut down for every PC at once. It's also where you turn on the phone remote.

![The Controls page](docs/images/controls.png)

**Automation** switches layouts, dims or locks at a time of day or when you open a program, and sends a program's windows to the PC and screen you choose. [Commands](docs/commands.md) lists what automation and scripts can do.

![The Automation page](docs/images/automation.png)

## Calls with one headset

Your work PC is in a Teams call and your headset is plugged into the personal one:

1. On the work PC, install the free [VB-CABLE](https://vb-audio.com/Cable/) and restart it. It's a pretend microphone, which Windows needs and DeskFlip can't supply itself.
2. On the personal PC, open the work PC's page. Turn on **Play it on this PC** and **Microphone**. The bar under it moves when you speak.
3. In Teams on the work PC, choose **CABLE Output** as the microphone.

While it's on, a card says who can hear you, with a button to stop.

On the same page, pick which microphone, webcam and speakers this PC uses. You can change them in the middle of a call.

**The webcam** works the same way, and needs Windows 11 on the work PC instead of VB-CABLE. Turn on **Camera** on its page, then choose **DeskFlip Camera** in Teams. Your webcam stays off until a program there opens it.

**A game controller** needs the free [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases/latest) driver on the PC with the game. Turn on **Controller** on its page. Vibration doesn't come back.

## Your phone or tablet

Turn on **Phone remote** on the Controls page, open the address it shows, and type the six digits. To keep it as an app, use **Add to Home Screen** in the phone's share menu.

- **Send files here** lets the phone send photos, files and links to any of your PCs.
- **Watch the screen** shows the PC's screen on the phone.
- **Type and click** adds a touchpad and a keyboard, and lets you tap on the screen itself. It works only when the phone and PC are both on your Tailscale account.

An iPad can show any of the PC's monitors. To make it an extra one, add a pretend monitor to Windows with a virtual display driver, and watch that.

## Sleep and lock screens

- **While you're using any PC on the desk, the others stay awake.** Turn off **Keep my PCs awake together** if you'd rather they didn't. It doesn't stop a PC from locking.
- **If a PC goes dark anyway**, its monitor and your mouse go back to a PC that's on. Click the sleeping one in the dock, or switch to it, to wake it. That needs Wake on LAN turned on in that PC's BIOS and network card, and usually a wired connection.
- **To unlock a PC from the shared keyboard**, turn on **Unlock from other PCs** in the settings of the PC you want to unlock. Then switch to it and type the password. DeskFlip has already sent it Ctrl+Alt+Del. This also covers administrator prompts.
- **After a restart**, the same setting lets you sign in from another PC. The restarted PC has to reach the network before anyone signs in: a cable does, and so does Wi-Fi that's saved for all users. Over Tailscale, turn on **Run unattended** in its menu.
- The real `Ctrl+Alt+Del` always goes to the PC the keyboard is plugged into. Windows doesn't let any program change that. `Ctrl+Alt+End` is the one for the PC you're using.

## Limits

- Without **Unlock from other PCs**, another PC's lock screen, sign-in screen and administrator prompts can't be controlled.
- A disk password or PIN asked for before Windows starts has to be typed at the PC.
- Protected video, such as Netflix in some browsers, shows black in a window from another PC.
- Another PC's sound arrives about a tenth of a second late, and so does your voice on a call there.
- Video needs a decent link and works best in one window. For games and films, switch the monitor to that PC.
- Files are limited to 2 GB per drag by default. `max_file_mb` in the settings file changes it.

## Security

- Everything between PCs is encrypted with AES-256 and authenticated with HMAC-SHA256, using fresh keys for each connection.
- **A PC has to be allowed once by someone at one of yours.** Each PC has a key of its own and proves it on every connection, so knowing the pairing code or using a familiar name isn't enough. PCs already in use when you update from 4.1 are allowed without asking, for the first 30 minutes.
- **An allowed PC can do everything until you limit it**, including letting others in. One with any limit can't let others in. Limits are enforced on the PC they protect.
- Limits guard against mistakes and snooping, not against someone who already controls the PC they're set on. A PC that may use the keyboard and mouse can, in the end, do whatever you can.
- Over Tailscale, DeskFlip hears only from your own account's devices. Shared, tagged and other people's devices are refused.
- **Unlock from other PCs** is off until you turn it on. It adds a Windows service that runs as the system account, because Windows lets nothing less type on a lock screen, and it allows services to send Ctrl+Alt+Del. The service accepts input only from DeskFlip itself, running as administrator from Program Files, and only while a lock screen or prompt is showing. Passwords are passed along, never stored or logged. Turning it off removes all of it. With it on, any PC allowed to use the keyboard and mouse there can approve administrator prompts.
- For signing in after a restart, the service keeps its own encrypted copy of the settings that only administrators and the system can read. Until someone signs in it serves only the sign-in screen: no files, clipboard or programs, and PCs it doesn't know are refused.
- Updates come only from this repository's releases, and each download is checked against the SHA-256 that GitHub publishes. That protects against a damaged or swapped download. It doesn't protect against someone who can publish releases here. Signing does, once it's switched on: see [Releasing](docs/releasing.md). You can turn off automatic updates in Settings.
- **Clipboard history** stays in memory and is gone when DeskFlip restarts. Password managers are skipped.
- **File search** covers your Desktop, Documents, Downloads, Pictures, Videos and Music. An allowed PC that may exchange files can search those and fetch from them, and each fetch is written in the connection history.
- **The phone remote** is off until you turn it on. It answers only your own network and tailnet, needs a six-digit code once for each phone, and can't type, open programs, restart a PC or read your clipboard. Watching the screen, and typing and clicking, are two more switches, both off at first. A card says when either is in use, with a button to stop it. Typing is refused unless the phone comes in over your own Tailscale account, so nobody on the Wi-Fi can read what you type or take over. Its page isn't encrypted on your Wi-Fi, so leave it off on networks you share with people you don't trust.
- **The settings file**, which holds the list of allowed PCs, can be changed only by an administrator. Before 5.1, any program running as you could change it. It's in `Program Files\DeskFlip\Settings`, and uninstalling moves it back to your own folder.
- **The microphone, webcam and controller** go to another PC only after you turn them on here, and a card shows the whole time. The webcam itself is on only while a program there uses it.
- **Notifications** leave a PC only if you turn that on there. They can hold messages and sign-in codes, so think before turning it on for a work PC.
- **The pretend camera** is a small file Windows' own camera service loads from Program Files. It has no network access of its own and shows only what DeskFlip gives it. **Voice** listens for a few seconds after its shortcut and at no other time, and nothing is recorded or sent anywhere.
- **Commands** are accepted only from programs running as you on the same PC.
- **An organization can fix settings** in the registry under `HKLM\SOFTWARE\Policies\DeskFlip`, using the names from the settings file: `share_clipboard`, `share_files`, `share_windows`, `share_input`, `use_tailscale`, `auto_update`, `phone`, `phone_sees`, `phone_types`, `notifications`, `glow`, `history`, `new_pcs`, `max_file_mb`, `keep_awake`, `cross_edges`, `dock`.
- DeskFlip never logs keystrokes or clipboard contents. It contacts GitHub to check for updates, and nothing else outside your own PCs.
- Security software may flag it, because sharing a keyboard uses the same Windows feature a keylogger would. All the source is here.
- On a PC your employer owns, check that you're allowed to run it. Clipboard, file and window sharing can each be turned off.

To report a security problem, see [SECURITY.md](SECURITY.md).

## If something's wrong

| Problem | Try |
|---|---|
| A monitor doesn't switch | Turn on DDC/CI in the monitor's menu. Then see DeskFlip's Monitors page. |
| A monitor jumps back | Turn off automatic input switching in the monitor's menu. |
| The PCs don't see each other | Check that they run the same version. On a local network, a VPN on either PC may block local traffic. |
| A Tailscale PC doesn't appear | Check that both PCs are signed in to the same account and that neither is a tagged device. |
| A PC says it needs an update | Choose **Update it** on the PCs page, or run the newest `Install.cmd` there. |
| A PC won't wake | Turn on Wake on LAN in its BIOS and in its network card's settings. |
| The other side of a call can't hear you | Pick **CABLE Output** as the microphone in the calling app. On this PC, allow desktop apps under Windows' Settings, Privacy, Microphone. |
| A program can't find DeskFlip Camera | Turn **Camera** on first, then restart the program. The PC using it needs Windows 11. |
| A game doesn't see the controller | Install ViGEmBus on the PC with the game, and restart the game. |
| Windows bunch up on one screen | The monitor disappears from Windows when it switches away. An HDMI dummy plug fixes that. |

On the Monitors page, **Copy report** collects what's needed to [open an issue](https://github.com/jpzllkfl/Deskflip/issues). Read it before posting: it includes PC names and monitor serial numbers.

## Code signing policy

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org), once the application is approved. [The policy](docs/code-signing.md) says who can release, what gets signed, how to check a download, and what DeskFlip changes on a PC.

## Building it

There's nothing to install. `build.cmd` uses the C# compiler that's already in Windows, and `build.cmd test` runs the tests too. The pretend camera is the one part in C++: `cam\build.cmd` builds it if you have Visual Studio's C++ tools, and everything else works without it. Running `Install.cmd` from a copy of the source builds and installs it.

[How it works](docs/how-it-works.md) explains the design and what each file does. [The connection](docs/protocol.md) is written down for other systems. [CHANGELOG.md](CHANGELOG.md) lists what changed, and [ROADMAP.md](ROADMAP.md) what could come next.

**Releasing:** set the version in `src/Update.cs`, add it to `CHANGELOG.md`, then on GitHub open **Actions**, **Build**, **Run workflow**. That builds, tests and publishes it, and checks that an older copy can update itself to it. Installed copies pick it up within hours. [Releasing](docs/releasing.md) covers signing.

## Licence

[MIT](LICENSE). Use it, change it and share it, as long as the notice stays with it.
