# How it works

DeskFlip is one program that runs on every PC. The PCs are equals, except that one of them has the keyboard and mouse.

## Near and far

Each PC reads its monitors' serial numbers. Two PCs that see the same serial are cabled to the same monitor and are **near**. They share monitors and the keyboard. All others are **far**. They share windows, screens, files and the clipboard.

## Switching monitors

Monitors accept commands over the video cable (DDC/CI). Command `0x60` selects the input. DeskFlip learns which input each PC is on, and asks whichever PC can currently reach the monitor to change it. Some monitors answer only the PC on screen, or misreport their input, so each PC tries and the result is checked.

## Keyboard and mouse

The keyboard PC uses low-level Windows hooks. While you're on another PC, events are held back locally and sent there, where `SendInput` replays them. DeskFlip runs as administrator so this works in administrator windows too.

## Windows from another PC

The PC running the program captures the window with `PrintWindow`, compares it in tiles with the last picture, and sends the tiles that changed. The other PC shows them in an ordinary window with a native frame, so snapping and the taskbar work.

For each tile it picks the cheapest of these:

| Tile | Used for |
|---|---|
| Movement | Scrolling: "this area moved up 40 pixels" |
| Lossless | Text and flat colour, on fast links |
| Lossless, compressed | The same, on slower links |
| JPEG, then lossless | Busy pictures on slow links: soft at once, then exact |

The receiver confirms each update, and the sender never gets far ahead of it. A slow link lowers the frame rate instead of building up delay.

A whole screen works the same way, using the monitor instead of a window.

## Dragging files

Windows won't let Explorer drop onto a program running as administrator, and DeskFlip is one. So a small helper, `DeskFlipHand.exe`, runs as the ordinary user. When a drag reaches the edge, it briefly appears under the pointer, takes the file names, and ends the drag there. The helper on the other PC starts a real Windows drag with files that are on their way. If you drop before they've arrived, the drop waits.

The two halves talk over a named pipe with a random name that only the same user can open, and the main program checks that the process on the other end is the one it started.

## Connections

- **Local network:** PCs announce themselves by UDP broadcast on port 47800 and connect by TCP. Keys come from the pairing code through PBKDF2.
- **Tailscale:** DeskFlip asks the Tailscale app for the device list. It connects to devices with the same account ID, and accepts connections only from those addresses. Tailscale has already proved who they are, so no code is needed. Keys are exchanged fresh for each connection.

Each pair of PCs has one connection for input, where delay matters, and separate ones for windows and files.

## Updates

DeskFlip checks this repository's releases every six hours and picks the highest version number. It downloads `DeskFlip.zip` over HTTPS, compares it with the SHA-256 GitHub lists for it, renames the running program and puts the new one in its place. If any step fails, the old one goes back. "Update every PC" tells the others to fetch it from GitHub themselves, so one PC can't hand another a modified program.

## The source

Everything is in `src`, written in C# 5 so the compiler in Windows can build it.

| File | Holds |
|---|---|
| `App.cs` | Start-up, tray icon, installing |
| `Engine.cs` | Who owns which monitor, switching, moving between PCs |
| `Monitors.cs` | Talking to monitors |
| `Input.cs` | Capturing and replaying keyboard and mouse |
| `Link.cs` | Discovery, encryption, connections, message types |
| `Tail.cs` | Finding PCs on Tailscale |
| `Share.cs` | Capturing and sending windows and screens |
| `Portal.cs` | Showing windows from other PCs |
| `Pixels.cs` | Picture codec and scroll detection |
| `Hands.cs` | Dragging files, and the helper |
| `Clip.cs` | Clipboard and file transfer |
| `Apps.cs` | Start menu apps |
| `Desk.cs` | Desk view |
| `Dock.cs` | The dock |
| `Ui.cs` | Settings, setup, on-screen labels |
| `Update.cs` | Updates, and the version number |
| `Config.cs`, `Native.cs` | Settings file, Windows calls |

Any change to the messages in `Link.cs` needs a new protocol tag there, so that mismatched versions refuse each other instead of misreading.
