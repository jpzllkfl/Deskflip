# Roadmap

What's left after 5.0. Size is a rough guide: **S** is a sitting, **M** is several, **L** is a project of its own.

## Waiting on a decision or a purchase

| What | What it needs |
|---|---|
| Signed updates | The code is in. Create the key once, see [Releasing](docs/releasing.md) |
| No more "unknown publisher" warning | A code-signing certificate, paid for every year |
| Letting others use or contribute to the code | Choosing a licence |
| Mac version | A Mac to build and test on, and a paid Apple developer account to install cleanly |
| iPhone and iPad app | The same. The phone page covers the remote part today |
| Outside security review | Someone independent, before recommending this to people with something to lose |

## Next

| What | Why | Size |
|---|---|---|
| Try 5.0 on real desks | Brightness, stacked monitors and Linux have only met stand-in monitors | S |
| Resume big transfers | Carry on after a dropped connection instead of starting again | M |
| Settings only administrators can change | Today another program running as you could edit the list of allowed PCs | M |
| Smooth video from far PCs (H.264 or HEVC on the graphics card) | Today's picture is best at text. Video over the network is choppy | L |
| Microphone and headset on any PC | Take a Teams call on the work PC with the headset on the personal one. Needs a virtual sound device, so a signed driver | L |
| Webcam on any PC | The same idea and the same driver problem | L |
| Game controllers and pens | Also a driver | L |
| One notification centre | Windows only shows notifications to apps installed as packages, so DeskFlip would need a second form of installer | M |

## Linux

| What | Size |
|---|---|
| Files and pictures on the clipboard | M |
| Being the PC with the keyboard | M |
| Wayland. [lan-mouse](https://github.com/feschber/lan-mouse) shows it can be done on GNOME and KDE Plasma through their input portals | M |
| Windows and screens over the network | L |
| A settings window, and updating by itself | M |

## Mac, when there's a Mac

The shared core should build there as it does on Linux. [m1ddc](https://github.com/waydabber/m1ddc) shows monitors can be switched over USB-C and DisplayPort on Apple Silicon. The order would be keyboard, mouse and switching (**M**), then clipboard with Ctrl and Cmd translated (**M**), then windows (**L**).

## The fun ones

- An iPad or an old laptop as a third monitor for whichever PC you like.
- A strip of light around the active screen in that PC's colour, on the monitor or on smart lights behind it.
- Talk to it: "put the server on the left".
- Hold Shift while dragging a browser window and the page opens for real on the other PC.
- Sit down at another desk with DeskFlip and your layout appears.
- A scrubber through what was open where, for getting back to this morning's setup.

## Not planned

- **A cloud service or account.** Talking directly is the point.
- **Real Ctrl+Alt+Del for another PC.** Windows gives it to the PC the keyboard is plugged into. Ctrl+Alt+End does the job.
- **Getting around protected video.** It stays black.
