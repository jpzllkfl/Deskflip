# Commands

Anything here can be run by automation, a script, a Stream Deck button or a shortcut:

```
"C:\Program Files\DeskFlip\DeskFlipHand.exe" /do layout 2
```

It prints the result and exits with 0 if it worked, 1 if not. DeskFlip has to be running.

| Command | Does | From a phone |
|---|---|---|
| `layout 1` to `layout 9`, or `layout Work` | Switches to a saved layout, by number or name | Yes |
| `home` | Every screen to the PC with the keyboard | Yes |
| `keep 2`, `unkeep 2` | Layout 2 brings its programs and windows back from now on, or stops doing that | No |
| `mute` | Mutes every microphone on every PC | Yes |
| `unmute` | Turns them on again | No |
| `undo` | Goes back to the DeskFlip version from before the last update, on this PC | No |
| `report` | Puts a report of what happened lately on the desktop, for when something goes wrong | No |
| `show Work left` | Puts a PC on one screen: left, right, top, bottom or a number | Yes |
| `brightness 40`, `contrast 60` | Sets every monitor, 0 to 100 | Yes |
| `dim` | Switches between dim and normal | Yes |
| `lock`, `sleep` | Every PC, or one: `lock Work` | Yes |
| `wake Plex` | Wakes a sleeping PC | Yes |
| `copy some text` | Puts text on the clipboard | Yes |
| `open https://example.com on Work` | Opens a web address on a PC | No |
| `mic Work`, `mic off` | Lends that PC this one's microphone | No |
| `camera Work`, `camera off` | Lends that PC this one's webcam | No |
| `pad Work`, `pad off` | Lends that PC this one's game controller | No |
| `notifications` | Opens the list of notifications | No |
| `listen` | Waits for something said, like Ctrl+Alt+Space | No |
| `restart`, `off` | Every PC, or one. Programs with unsaved work can still stop it | No |
| `desk`, `find`, `history`, `shot` | Opens Desk view, file search or clipboard history, or copies the screen | No |
| `status` | Everything DeskFlip knows about your screens and PCs, as JSON | Yes |

## Automation in the settings file

The Automation page covers the usual cases. The file takes any command:

```
auto.1 = time 22:00 every | brightness 20
auto.2 = time 08:30 weekdays | layout 2
auto.3 = app obs64.exe | show Plex right
open.1 = slack.exe | Work | 2
```

Days are `weekdays`, `weekends`, or anything else for every day. Times run on the PC with the keyboard. `open` lines are program, PC and screen number.

## From other devices on your network

With the phone remote on, a connected phone or tool can `POST` a command to `http://<pc>:47880/do`. To connect a tool, `POST` the six digits to `/pair`. The reply is `ok` and a token, which goes in the header `Authorization: Bearer <token>`. That's enough for Home Assistant, a Stream Deck web action or a shortcut on your phone.

This page isn't encrypted on your Wi-Fi. Someone already on the same network with the right tools could copy a token and use it for the commands marked Yes above. Over Tailscale it's encrypted.
