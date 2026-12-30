# Roadmap

What's left after 5.1. Size is a rough guide: **S** is a sitting, **M** is several, **L** is a project of its own.

## First: real desks

Everything is tested by machines: Windows, Linux and Mac on GitHub, and a simulated desk with several PCs. Some things only a real desk can show:

- Brightness, and monitors one above the other, on real monitors.
- A real Teams call with a headset on another PC.
- Video between two PCs with ordinary graphics cards.
- Linux and Mac on a desk with Windows PCs.

## Waiting on a decision or a purchase

| What | What it needs |
|---|---|
| Signed updates | The code is in. Create the key once, see [Releasing](docs/releasing.md) |
| No more "unknown publisher" warning | A code-signing certificate, paid for every year |
| Letting others use or contribute to the code | Choosing a licence |
| A Mac version that installs without warnings, and an iPhone or iPad app | A paid Apple developer account |
| Outside security review | Someone independent, before recommending this to people with something to lose |

## Waiting on a driver

Windows accepts new devices only from signed drivers, which need the certificate above and Microsoft's approval.

| What | Until then |
|---|---|
| A microphone without VB-CABLE | VB-CABLE is free and does the job |
| Webcam on any PC | Plug it into the PC with the call |
| Game controllers and pens | Plug them into the PC with the game |

## Next

| What | Why | Size |
|---|---|---|
| One notification centre | Windows only shows notifications to apps installed as packages, so DeskFlip would need a second form of installer, and a certificate | M |
| Linux or Mac as the PC with the keyboard | Today they can be used from a Windows PC, not the other way round | M |
| Pictures and files copied from a Mac | They already go to it | S |
| Linux on Wayland | [lan-mouse](https://github.com/feschber/lan-mouse) shows it can be done on GNOME and KDE Plasma through their input portals | M |
| A settings window and automatic updates on Linux and Mac | Both use commands today | M |
| Linux and Mac windows and screens over the network | Moving windows works between Windows PCs only | L |

## The fun ones

- An iPad or an old laptop as a third monitor for whichever PC you like. The phone page can already show a screen.
- Smart lights behind the monitors in the active PC's colour.
- Sit down at another desk with DeskFlip and your layout appears.
- A scrubber through what was open where, for getting back to this morning's setup.

## Not planned

- **A cloud service or account.** Talking directly is the point.
- **Real Ctrl+Alt+Del for another PC.** Windows gives it to the PC the keyboard is plugged into. Ctrl+Alt+End does the job.
- **Getting around protected video.** It stays black.
