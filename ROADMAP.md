# Roadmap

What DeskFlip could grow into, in the order I'd do it. Nothing here is promised. Size is a rough guide: **S** is a sitting, **M** is several, **L** is a project of its own.

## Next

| What | Why | Size |
|---|---|---|
| Switch on signed updates | The code is in. It needs a key, see [Releasing](docs/releasing.md) | S |
| Code-signing certificate | Ends the "unknown publisher" warning, and helps with security software. Costs money every year | S |
| Choose a licence | Until there is one, nobody else may use or contribute to the code | S |
| Sound: mute the other PC's own speakers, and a volume for each PC | Today you hear it in both places | S |
| Microphone and headset on any PC | Take a Teams call on the work PC with the headset on the personal one. Needs a virtual sound device, which means a signed driver or one the user installs | L |
| Webcam on any PC | The same idea, and the same driver problem | L |
| Video-coded streaming for far screens (H.264 or HEVC on the graphics card) | Smooth video and scrolling from PCs without a cable. Today's picture is best at text | L |
| Arrange monitors freely | Stacked, three or more, or different sizes, by dragging them into place | M |

## Everyday features

| What | Why | Size |
|---|---|---|
| Clipboard history across PCs | Pick from the last things copied anywhere, with password managers still skipped | M |
| One notification centre | See another PC's notifications on the one you're using | M |
| Layouts that switch by themselves | By time, by app or when a meeting starts. "Work at 9, both monitors" | M |
| Rules for windows | This app always opens on that monitor, from that PC | M |
| Search every PC's files from Desk view | Find it wherever it is, then drag it out | M |
| Resume big transfers | Carry on after a dropped connection instead of starting again | M |
| Brightness, contrast and volume of the monitors | DeskFlip already talks to them. Match both with one slider, dim at night | S |
| Screenshot any screen to any PC | One shortcut, any monitor, paste anywhere | S |
| Lock, sleep, restart or wake every PC at once | From the dock, or a shortcut | S |
| Pen, touch and game controllers | Forwarded like the mouse. Controllers need a virtual device driver | L |

## Security and running it at work

| What | Why | Size |
|---|---|---|
| Move the main settings to storage only administrators can change | Today another program running as you could edit the list of allowed PCs | M |
| Ask before each connection, for chosen PCs | For a PC that should never be used unattended | S |
| Record of who connected and when | Kept on each PC, with no contents | S |
| Limits by time or by network | Work PC only on weekdays, or only from home | M |
| Lock when you walk away | Your phone or a Bluetooth device leaves, and every PC locks | M |
| Windows Hello or a security key to allow a new PC | Someone at an unlocked PC couldn't let another one in | M |
| Settings an IT department can enforce, and an MSI installer | Needed before a company would roll it out | M |
| Outside security review | Before recommending it to anyone with something to lose | L |

## Other platforms

DeskFlip uses Windows directly almost everywhere, so each new system needs its own capture, input, clipboard and window code. **The first step is shared**: write the connection down as a specification and move it into a portable core, with a test suite any version can be checked against (**L**).

| Platform | What's possible | The hard part | Size |
|---|---|---|---|
| Windows on ARM | Everything | The app should run under emulation already, but nobody has tried. A native build is better | S |
| Linux, keyboard, mouse and monitor switching | Good. X11 is well understood. On Wayland, [lan-mouse](https://github.com/feschber/lan-mouse) already shares input on GNOME and KDE Plasma through the official portals | Clipboard on Wayland isn't there yet. Each desktop behaves a little differently | M |
| Linux, windows and screens | Possible through PipeWire | Windows can't be moved from outside on Wayland, so whole screens first | L |
| macOS, keyboard, mouse and clipboard | Good. Needs the Accessibility permission | Shortcuts have to be translated between Ctrl and Cmd. Needs a paid Apple developer account to install cleanly | M |
| macOS, monitor switching | On Apple Silicon, [m1ddc](https://github.com/waydabber/m1ddc) does this over USB-C and DisplayPort | The built-in HDMI port on some Macs doesn't pass these commands to most tools | M |
| macOS, windows and screens | Good, through ScreenCaptureKit | Per-window capture asks for permission again from time to time | L |
| Steam Deck and other Linux handhelds | As a far PC, or cabled through a dock | Follows Linux | M |
| Android | A remote for the dock, clipboard and files. Seeing a far PC's screen | Controlling Android from a PC needs an accessibility service | M |
| iPhone and iPad | A remote for the dock, and sharing to a PC. An iPad could show a PC's screen | Apps can't control the system or read the clipboard in the background | M |
| Web page on your own network | Switch monitors from any phone without an app | It has to be as locked down as the rest | S |

**If I picked an order:** portable core, then Linux input and switching, then macOS input and switching, then the phone remote. Windows from other systems come last, because they cost the most.

## The fun ones

- **iPad or old laptop as a third monitor** for whichever PC you like.
- **A strip of light around the active screen** in that PC's colour, on the monitor or on smart lights behind it.
- **Talk to it:** "put the server on the left", "send this to work".
- **A plug-in and command line**, so Stream Deck, Home Assistant and scripts can switch layouts.
- **Carry an app's state across:** drag a browser window with Shift and it opens for real on the other PC, on the same page, instead of being shown from the first.
- **Follow me:** sit down at another desk with DeskFlip and your layout appears.
- **Timeline:** a scrubber through what was open where, for getting back to this morning's setup.
- **Guest mode:** lend someone a screen and nothing else for ten minutes.
- **Hand a screen to a colleague** on another tailnet, view-only, and it ends when you close it.
- **Say what's on another PC:** have a model on your own hardware read a far screen aloud or summarise a long log.

## Not planned

- **A cloud service or account.** Talking directly is the point.
- **Real Ctrl+Alt+Del for another PC.** Windows gives it to the PC the keyboard is plugged into. Ctrl+Alt+End does the job.
- **Getting around protected video.** It stays black.
