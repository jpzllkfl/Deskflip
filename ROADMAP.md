# Roadmap

What's left after 5.4. Everything here is free to do: nothing on it needs a paid certificate or account.

## First: real desks

Everything is tested by machines: Windows, Linux and Mac on GitHub, and a simulated desk with several PCs. Some things only a real desk can show:

- Brightness, and monitors one above the other, on real monitors.
- A real Teams call with the headset and webcam on another PC.
- A game with a controller from another PC. The test machines run Windows Server, which lacks the Xbox controller driver that Windows 10 and 11 have, so buttons and sticks are untested.
- Linux and Mac on a desk with Windows PCs.

## Next

| What | Why | Size |
|---|---|---|
| Windows from another PC, shown on Linux or a Mac | It works in the other direction today | L |
| Showing a Linux PC's windows from GNOME, Hyprland or Sway on Wayland | KDE Plasma and X11 work today. Each of the others needs its own way of taking the picture | M |
| A settings window on Linux and Mac | They use commands and a settings file today | M |
| Controller vibration | The driver reports it. It has to travel back | S |
| Webcam on Windows 10 | Windows 11 added what this uses. Windows 10 would need an older kind of camera filter | M |

## The fun ones

- Smart lights behind the monitors in the active PC's colour.
- Sit down at another desk with DeskFlip and your layout appears.
- A scrubber through what was open where, for getting back to this morning's setup.

## What free can't do

- **Remove the "unknown publisher" warning.** Windows trusts only certificates from paid authorities. The [SignPath Foundation](https://signpath.org) signs open-source projects for nothing, if it accepts them.
- **Put an app in Apple's App Store, or skip macOS's warnings.** Both need a paid developer account. The home-screen app and the steps in the Mac readme get round it.

## Waiting on a decision

- **Signed updates.** The code is in, and it costs nothing. Create the key once, see [Releasing](docs/releasing.md).
- **Free code signing.** The project has the open-source licence that SignPath asks for, so it can apply.

## Not planned

- **A cloud service or account.** Talking directly is the point.
- **Real Ctrl+Alt+Del for another PC.** Windows gives it to the PC the keyboard is plugged into. Ctrl+Alt+End does the job.
- **Getting around protected video.** It stays black.
