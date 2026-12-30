# How it works

DeskFlip is one program that runs on every PC. The PCs are equals, except that one of them has the keyboard and mouse.

## Near and far

Each PC reads its monitors' serial numbers. Two PCs that see the same serial are cabled to the same monitor and are **near**. They share monitors and the keyboard. All others are **far**. They share windows, screens, files and the clipboard.

## Switching monitors

Monitors accept commands over the video cable (DDC/CI). Command `0x60` selects the input. DeskFlip learns which input each PC is on, and asks whichever PC can currently reach the monitor to change it. Some monitors answer only the PC on screen, or misreport their input, so each PC tries and the result is checked.

## Keyboard and mouse

The keyboard PC uses low-level Windows hooks. While you're on another PC, events are held back locally and sent there, where `SendInput` replays them. DeskFlip runs as administrator so this works in administrator windows too.

## Lock screens

Windows shows lock screens and administrator prompts on a separate desktop that ordinary programs can't see or type into, even as administrator. Only the system account can. **Unlock from other PCs** installs a service that starts a helper under that account on the visible desktop. The app hands its input to the helper only while such a screen is up, and the helper drops anything that arrives afterwards, so the end of a password can't land in a document. Ctrl+Alt+Del is sent with `SendSAS`, the call Windows provides for this.

Each side checks that the other end of the pipe is this same program file in Program Files, and the pipe admits only programs running as administrator.

Before anyone has signed in, no app is running. The service then starts the same program in a bare mode, as the system account, that connects to known PCs and offers only the sign-in screen and the keys to use it. The settings it needs are in `service.dat`, encrypted for that machine and readable only by administrators and the system. When someone signs in it tells the others, closes, and the app takes over.

## Sleep

Each PC tells the others when it's about to sleep, when its screens go dark and when it locks. The keyboard PC decides who owns a monitor. When an owner stops answering for 8 seconds, or says it's going to sleep, its monitors go to a PC that's still there. DeskFlip remembers the layout and restores it if the PC returns within 90 seconds and nothing else has been switched.

Every five seconds the keyboard PC also asks each monitor which input it's showing. It believes the answer only from a monitor that has answered correctly since the last switch, because some monitors always name the input of whoever is asking.

## Windows from another PC

The PC running the program captures the window with `PrintWindow`, compares it in tiles with the last picture, and sends the tiles that changed. The other PC shows them in an ordinary window with a native frame, so snapping and the taskbar work.

For each tile it picks the cheapest of these:

| Tile | Used for |
|---|---|
| Movement | Scrolling: "this area moved up 40 pixels" |
| Lossless | Text and flat colour, on fast links |
| Lossless, compressed | The same, on slower links |
| JPEG, then lossless | Busy pictures on slow links: soft at once, then exact |

| H.264 video | Any change too big to go through in about a hundredth of a second: a window being dragged, a page flicking by, a film. The film covers the whole picture, but only the parts that changed are drawn from it, and each is sent exactly a quarter of a second after it stops |

The receiver confirms each update, and the sender never gets far ahead of it. A slow link lowers the frame rate instead of building up delay.

A whole screen works the same way, using the monitor instead of a window.

## Dragging files

Windows won't let Explorer drop onto a program running as administrator, and DeskFlip is one. So a small helper, `DeskFlipHand.exe`, runs as the ordinary user. When a drag reaches the edge, it briefly appears under the pointer, takes the file names, and ends the drag there. The helper on the other PC starts a real Windows drag with files that are on their way. If you drop before they've arrived, the drop waits.

The two halves talk over a named pipe with a random name that only the same user can open, and the main program checks that the process on the other end is the one it started.

## Connections

- **Local network:** PCs announce themselves by UDP broadcast on port 47800 and connect by TCP. Keys come from the pairing code through PBKDF2.
- **Tailscale:** DeskFlip asks the Tailscale app for the device list. It connects to devices with the same account ID, and accepts connections only from those addresses. Tailscale has already proved who they are, so no code is needed. Keys are exchanged fresh for each connection.

Each PC has an RSA key of its own. Once the encrypted link is up, each side signs a value unique to that link, which proves who it is and can't be replayed on another. A PC whose key isn't on the list waits until someone allows it, and nothing else it sends is read. The six digits come from both keys, so they differ if anything sits in between.

What a PC may do is checked where its messages arrive, in `Engine.Permits` and in `Clip.cs`, not where they're sent.

Each pair of PCs has one connection for input, where delay matters, and separate ones for windows, files and sound.

## Sound

The PC that's playing something records its own output, a feature Windows calls loopback, and sends 10 ms at a time. It's sent as is on the local network and squeezed to a quarter over Tailscale. The other PC keeps about 60 ms in hand to ride out bumps, and skips ahead if it falls more than 200 ms behind. Two PCs can't play each other's sound at once, because it would echo.

A microphone goes the other way along the same path. Only a driver can add a microphone to Windows, so the far end plays your voice into VB-CABLE, whose other end is one.

## Far away

Each connection keeps two numbers: how long a reply takes, and how much gets through. Only a picture that had to wait its turn says anything about the second, so distance isn't taken for slowness. A new picture is taken only when it would go straight through, which keeps old ones from queueing ahead of it.

On another PC's whole screen, that PC says where the title bar under the pointer is and which window it belongs to. When you drag it, your PC lifts that window off the picture and moves it at once, and puts it down when the real one has caught up.

Before a distant PC's first window is touched, it notes where all its windows are. They go back when you've been gone for 45 seconds, or as soon as somebody uses that PC's own mouse or keyboard.

## Links

When you've just clicked a browser window, the next click asks Windows' accessibility interface what's under the pointer. If it's a link to another site, the address goes to the PC with that browser window, which brings it forward and hands the address to that browser. Nothing is looked at unless a browser was clicked in the last minute.

## Webcam

Since Windows 11, a program can add a camera without a driver: Windows' camera service loads a small library and asks it for pictures. That library is `cam/Cam.cpp`. It reads the latest picture from memory it shares with DeskFlip, and notes there that somebody is watching. DeskFlip passes that on, so the real webcam runs only while it's wanted. Pictures cross as H.264, at 1280 by 720.

## Controllers

The controller is read with XInput 250 times a second and sent when something changes. On the other side, the ViGEmBus driver plays the part of an Xbox controller.

## Notifications

Windows keeps recent notifications in a small database in your profile. A PC that shares them looks there every second and a half, using the SQLite library that comes with Windows, and sends on the words of anything new. It only reads.

## Files that stop halfway

If the connection drops during a transfer of files, both ends hold on to it for three minutes. When the PCs meet again, the receiver says how much of which file it has, and the sender carries on from there.

## Settings

The settings hold the list of allowed PCs, so they're kept in `Program Files\DeskFlip\Settings`, in a folder for each Windows user that only administrators and the system can change. DeskFlip can because it runs as administrator. Settings from earlier versions are moved there once.

## Updates

DeskFlip checks this repository's releases every six hours and picks the highest version number. It downloads `DeskFlip.zip` over HTTPS, compares it with the SHA-256 GitHub lists for it, renames the running program and puts the new one in its place. If any step fails, the old one goes back. "Update every PC" tells the others to fetch it from GitHub themselves, so one PC can't hand another a modified program. If `SignKey` in `Update.cs` is set, the release also needs a signature made with the matching key.

## The source

Everything is in `src`, written in C# 5 so the compiler in Windows can build it.

| File | Holds |
|---|---|
| `Layout.cs`, `Rules.cs` | Which PC is on which monitor, what automation is made of. Shared with Linux and Mac |
| `Command.cs` | One list of commands for automation, phones and scripts |
| `Auto.cs` | Times, programs and where windows open |
| `Picker.cs` | Clipboard history and file search |
| `Phone.cs` | The phone page |
| `App.cs` | Start-up, tray icon, installing |
| `Engine.cs` | Who owns which monitor, switching, moving between PCs |
| `Monitors.cs` | Talking to monitors |
| `Input.cs` | Capturing and replaying keyboard and mouse |
| `Link.cs` | Discovery, encryption, connections, message types |
| `Power.cs` | Sleep, waking, handing monitors back, locking |
| `Secure.cs` | The service and helper for lock screens |
| `Trust.cs` | Who may connect, and what they may do |
| `Tail.cs` | Finding PCs on Tailscale |
| `Share.cs` | Capturing and sending windows and screens |
| `Portal.cs` | Showing windows from other PCs |
| `Pixels.cs` | Picture codec and scroll detection |
| `Video.cs` | H.264, through the codec in Windows |
| `Voice.cs` | Listening for a spoken command |
| `Webcam.cs`, `Pads.cs`, `Notices.cs` | Webcam, controllers, notifications |
| `Hands.cs` | Dragging files, and the helper |
| `Clip.cs` | Clipboard and file transfer |
| `Links.cs` | Links that open in the browser you clicked |
| `Grab.cs` | Copying the screen fast, and judging the connection |
| `Sound.cs` | Playing another PC's sound, lending it a microphone |
| `Pills.cs` | Cards in the corner: progress, and who's using this PC |
| `Apps.cs` | Start menu apps |
| `Desk.cs` | Desk view |
| `Dock.cs` | The dock |
| `Ui.cs` | Settings, setup, on-screen labels |
| `Update.cs` | Updates, and the version number |
| `Signing.cs` | Signing releases |
| `Config.cs`, `Native.cs` | Settings file, Windows calls |

`lite` is the smaller engine that Linux and Mac share: `Lite.cs` for being on the desk, `Host.cs` for having the keyboard, `Lend.cs` for showing windows elsewhere and `Fresh.cs` for updates. `linux/Linux.cs` and `mac/Mac.cs` are the parts that touch each system.

Any change to the messages in `Link.cs` needs a new protocol tag there, so that mismatched versions refuse each other instead of misreading.
