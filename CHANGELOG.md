# Changelog

## 5.8.0

**Throw a window**
- Let go of a window while it's still moving fast, and it flies to the next screen that way, whichever PC that screen is showing. An ordinary drag stays where you put it. To turn it off, set `throw = no` in the settings file.

**Send things from your phone**
- Photos, files, links and text, to any PC you choose on the phone page. Files land in Downloads. A single photo can be pasted straight away too.
- A link opens by itself over Tailscale. On plain Wi-Fi the PC asks first.
- An iPhone can have it in its share menu. The page shows how, and makes a key that can send things and do nothing else.
- Turn it off with **Send files here** on the Controls page.
- When there's a call on any PC, the phone page says so and has a **Mute** button.

## 5.7.0

**Peek**
- Hold **Ctrl+Alt** and the key above Tab, and the other PC's screen lies over the one you're on. Let go and it's gone. No monitor switches and no window moves.
- If that PC has no picture because its monitors are on another input and turned it off, it says so.

**Layouts that bring their programs along**
- Switch it on under the saved layouts on the Screens page. Pressing that layout then opens what's missing and puts every window back where it was, on each PC, with the same one on top and the same brightness. It works after a restart too.
- Each PC keeps its own list, opens only what's in its own Start menu, and writes down no window titles. A browser opens with whatever tabs it brings back by itself.

**Calls that follow you**
- When a call starts on another PC, it gets this PC's microphone and you hear it here. When you hang up, both go back. Switch it on for each PC, on its page under Sound and calls: **Connect by itself during calls**. It's off until you do. The microphone needs VB-CABLE on the other PC, as before.
- **Ctrl+Alt+M** mutes every microphone on every PC, and unmutes them. A card stays up while you're muted. The phone page can mute, but not unmute.

**One search box**
- **Ctrl+Alt+F** now finds open windows, programs, files and copied text on every PC. Before you type, it lists every open window. Enter goes to the window where it is, or brings it here if that PC isn't on a screen.

**Linux and Mac**
- **Settings.** Run `deskflip settings`, or on Linux right-click DeskFlip in the menu. A page opens where you allow, limit and remove PCs, switch layouts and change settings. Only that PC can reach it, only from the tab it opened in.

**Safer updates**
- **Go back.** Each update keeps the version before it. **Back to** in Settings puts every PC back, and that version won't install itself again. It appears from the next update on.
- **Try versions early**, in Settings, gets versions that are still being tried out. Everyone else only gets the ones that held up.
- Every download now comes with a record, signed by GitHub, of which source it was built from. [How to check it](docs/code-signing.md).
- Every release is scanned with Microsoft Defender each day, and installed and used under its live protection and the stricter rules companies use.
- With **Update by itself** off, DeskFlip no longer contacts GitHub until you ask it to.

## 5.6.0

**Switching screens**
- Every monitor changes at once, and straight away. They used to go one after the other, each after a question, and could wait behind other questions to the monitors.
- It checks whether each monitor went and stayed, and tries again after 1, 2.5 and 5 seconds. If one keeps refusing, it says so.
- Press several layouts quickly and the last one wins.
- Click a PC in the bar at the top, or flip the screen you're on with Ctrl+Alt+Page Up or Page Down, and the mouse and keyboard go to that PC, in the same spot. They used to stay behind on the other screen.
- Windows settle sooner after a switch, and all at once instead of sliding into place one by one.
- The label no longer pops up again for every monitor that comes back.
- Linux and Mac switch their monitors together too.

**More dependable**
- An error in one part no longer stops all of DeskFlip. If it does crash, it lets go of every key and starts again within a second or two.
- Copying a big picture or a large spreadsheet no longer freezes windows from other PCs.
- The monitors are asked which input they're on half as often.

**When something goes wrong**
- **Report a problem**, in Settings or the menu by the clock, puts one text file on your desktop with what happened lately on this PC and the ones it's connected to. It leaves out the pairing code, network addresses and your account name.

## 5.5.3

- **Clicks in Teams and other programs are instant again.** For a minute after you used a browser, DeskFlip held back clicks on anything that shows a hand pointer, such as chats and reactions, for up to a second and a half while it checked for a link. It now finds out while the pointer is hovering, and a click that isn't on a link goes straight through. This began in 5.3.0.
- It no longer checks at all when the link would open in the right browser window anyway, or in windows from another PC, which that PC takes care of.
- To turn off opening links in the browser you clicked last, set `links = no` in the settings file.

## 5.5.2

- **See how far away each PC is.** The PCs page shows the time there and back, and whether Tailscale connects the two directly or through a relay, which is slower. Changes go in the log, along with whether a PC's screen is being copied the fast or the slow way.
- Showing a PC's whole screen no longer asks its programs to describe themselves when the mouse nears the top right corner. In browsers, that could slow everything down until they were restarted. This began in 5.5.0.
- Less work in the background while keeping track of where windows are.

## 5.5.1

- **Split the desk and every window comes to the screen you can still see**, on both PCs. That now includes minimized windows, dialogs, windows from another PC, and anything that opens later.
- **Two screens and one screen each keep their own arrangement.** Tidy the windows on one screen however you like. With both screens back, everything is exactly as it was there, and splitting again brings back the one-screen arrangement.
- A window you'd carried over to the other PC comes home when that PC leaves the monitors, and goes out again when you split again.

## 5.5.0

- **Your windows are where you left them when a PC gets its screens back.** Switching a monitor to another PC can look like unplugging it, and Windows then squeezes every window onto what's left. DeskFlip now remembers each window's place, size and order for every set of screens, and puts them back, also when they were maximized or minimized. A window you moved in the meantime stays where you put it.
- **Linux: show another PC's windows here.** Press Ctrl+Alt+0, or start DeskFlip from the menu, and pick a window from any of your PCs. It opens as a normal window with your desktop's own title bar, and you can type in it, open its menus, move it and resize it. A PC's whole screen works too. No Windows PC is needed.
- **Linux with KDE Plasma on Wayland: its windows on your other PCs.** Menus and dialogs come along, and a screen scaled to 150% or 200% arrives sharp. Other Wayland desktops can show windows from other PCs, but can't lend their own yet.
- Closing one of those windows only puts it away. The program stays open on its own PC.
- On a Wayland desktop without Xwayland, DeskFlip could wait forever at startup. The installer now adds it.

## 5.4.1

- **Closing another PC's window only puts it away here.** The X, Alt+F4 and Close on the taskbar take it off this screen, and the program stays open on its own PC. To close the program itself, use the X on it in Desk view, or close it on its own PC.
- It goes back to exactly where it was on its own PC, also when it was snapped to half a screen.

## 5.4.0

- **Linux on Wayland**, including CachyOS and other Arch-based systems, with KDE Plasma, GNOME, Hyprland and others. Switching monitors, typing and pointing on it from another PC, using its keyboard for the others, and copying text, pictures and files.
- `deskflip selftest` on Linux says what works and what's missing.

## 5.3.0

- **Much faster over the internet**, above all with a big or ultrawide screen from another PC. A drag, a scroll or a video now goes as video from the first moment, only what moved is redrawn, and the screen is copied by the graphics card. DeskFlip also no longer takes distance for a slow connection.
- **Drag a window on another PC's screen and it moves with your mouse at once**, however far away that PC is.
- **A distant PC is left as you found it.** When you stop using it, or somebody sits down at it, its windows go back exactly where they were.
- **Links open in the browser window you just clicked.** Click a browser window on one PC, then a link on another, and it opens there. Nothing to set up.
- **Pick your microphone, speakers and webcam** on a PC's page, and change them in the middle of a call. A meter shows that you're heard, and an unplugged headset no longer ends the call.
- DeskFlip now says so when the other PC lacks VB-CABLE, speakers or Windows 11, instead of seeming to work. If VB-CABLE has made itself that PC's speakers, it gives the sound back to the real ones.
- Parts of a window that had gone soft while moving stayed that way for as long as anything else on it changed, even a clock.

## 5.2.1

- **Drop a file into another PC's window.** Drag a file from this PC onto a window that belongs to another one, such as a chat in its browser, and let go. The file is copied over and lands in that program. Before, the drop often never finished.
- Change your mind and drag it back out, and nothing is sent to that program.
- **A mouse button or key could stay stuck down** if you let go at the moment DeskFlip was refreshing its hold on the mouse and keyboard. It now waits until nothing is held.
- A small file could arrive before the PC was told what it was for, which stopped the drop and briefly disconnected the two PCs.
- A full disk, or a virus scanner looking at a file as it arrives, no longer disconnects the PCs.

## 5.2.0

- **Use one PC's webcam on another.** Turn on **Camera** on a PC's page, and programs there can pick **DeskFlip Camera**. The webcam only switches on while a program is using it. That PC needs Windows 11, and no driver.
- **Use a game controller on another PC.** Turn on **Controller** on its page. That PC needs the free [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases/latest) driver.
- **Notifications from every PC** in one list, with `Ctrl+Alt+N`. A card appears when one arrives from a PC you can't see. It's off until you turn it on in Settings, on each PC you want to hear from.
- **The phone page is now an app** you can add to an iPhone, iPad or Android home screen. It has a touchpad and keyboard, and you can tap straight on the PC's screen. Both are off until you turn them on, and typing works only over Tailscale, where nobody can listen in.
- **A Linux PC or a Mac can be the one with the keyboard**, with the same shortcuts.
- **Linux and Mac windows on your Windows PCs**, from Desk view, and their whole screens too.
- **Pictures and files copied on a Mac** reach the other PCs.
- **Linux updates itself.** On a Mac, run `deskflip update`.
- Linux PCs and Macs signed in to your Tailscale account are found by themselves, as Windows PCs are.

## 5.1.0

- **Video from another PC plays smoothly.** When part of a window or screen keeps changing, that part is sent as H.264 video. It turns back into an exact picture as soon as it stops.
- **Your headset on any PC.** Turn on **Use this PC's microphone there** on a PC's page and take a call on it with the headset plugged in here. The other PC needs the free [VB-CABLE](https://vb-audio.com/Cable/).
- **Big transfers carry on after a dropped connection**, instead of starting again.
- **Open a link on the other PC** with `Ctrl+Alt+O`: copy an address first, and it opens there for real.
- **Say what you want.** Press `Ctrl+Alt+Space`, then "show work on the left" or "dim the screens". It listens for a few seconds after the key, and Windows does the recognizing on your PC.
- **See the screen from your phone**, if you turn it on under the phone remote. A card on the PC shows when a phone is watching.
- **A line of light** round the screen the mouse has just arrived on, in that PC's colour.
- **Settings are protected.** They move to a folder only administrators can change, so another program can't quietly add itself to your allowed PCs.
- **DeskFlip for Mac**, brand new and early. See [mac](mac/README.md).
- **Linux** now shares pictures and files too.
- Automation and scripts can call a layout by its name: `layout Work`.

## 5.0.0

Includes everything in 4.1.1 and 4.2.0 below.

- **Controls page.** Brightness and contrast for all your monitors with one slider. Lock, sleep, restart or shut down every PC at once.
- **Automation page.** Switch layouts, dim or lock at a time of day, or when you open a program. Pick the PC and screen a program always opens on.
- **Find a file on any PC**, with `Ctrl+Alt+F`. It searches Desktop, Documents, Downloads, Pictures, Videos and Music, and fetches what you pick. PCs that may exchange files with this one can search it too. Turn off **Exchange files** on a PC's page to stop that.
- **Clipboard history**, with `Ctrl+Alt+V`: what you've copied on any PC, searchable. It's kept in memory only, and password managers are skipped.
- **Copy a picture of the screen** with `Ctrl+Alt+S`, and paste it on any PC.
- **Phone remote.** A page on your own network for switching screens, dimming, locking, waking and sending text to your clipboard. Off until you turn it on.
- **Commands for scripts**, Stream Deck and shortcuts: `DeskFlipHand.exe /do layout 2`. See [Commands](docs/commands.md).
- **Hours for each PC:** weekdays, evenings and weekends, this network only, or ask every time. Visitors can be let in for an hour, or only to look.
- **Sound:** a volume for each PC, and a choice to silence its own speakers.
- **Monitors one above the other** work properly, even when Windows hides the one showing another PC. DeskFlip now calls them top and bottom.
- **A record of who connected**, and settings an organization can fix through the registry.
- **DeskFlip for Linux**, new and early: monitors, keyboard, mouse and text. See [linux](linux/README.md).

## 4.2.0

- **New PCs have to be allowed.** The pairing code or Tailscale only gets a PC as far as asking. Both PCs show the same six digits, and you choose Allow or Block. PCs you were already using carry on by themselves.
- **Limits for each PC.** Click a PC on the PCs page to choose whether it may use this one's keyboard and mouse, see its windows, read its clipboard, put things on it, exchange files, or hear it. You can also remove a PC, and make a new pairing code.
- **You can see when a far PC is using this one**, with a button to disconnect it.
- **Sign in after a restart.** A PC with **Unlock from other PCs** turned on now also answers at the sign-in screen, before anyone has signed in.
- **Play another PC's sound here.** Turn it on from that PC's page.
- **Progress for big files**, with the time left and a Stop button, on both PCs.
- Releases can now be signed with a key that never touches GitHub. Installed copies start insisting on it from the first release that contains the public half.
- Every PC needs this version to connect. One that's behind shows up on the PCs page with an **Update it** button.

## 4.1.1

- Teams and other web-based programs move as soon as you drag their title bar. Before, they could take half a second to let go.
- What you copy goes to the PCs you're using right away, instead of when you click into them. Pasting waits if it's still on its way, and a copy that doesn't arrive is sent again.
- Something copied on one PC now reaches all the others, not just the first one you go to.

## 4.1.0

- **When a PC sleeps, drops off or its screen goes dark, its monitor comes back to a PC you can use**, and so does the mouse. When it returns within a minute or two, its screen goes back too.
- If a monitor changes input by itself or with its own button, DeskFlip follows it.
- PCs on one desk stay awake together while you're using any of them. You can turn this off.
- A sleeping PC can be woken from the dock, or by switching to it. The PC has to support Wake on LAN.
- **Unlock from other PCs**, off until you turn it on in the settings of the PC you want to unlock. Switch to a locked PC and type its password. It also works for administrator prompts, and for far PCs whose screen you've opened.
- Switching to a locked PC sends its Ctrl+Alt+Del for you, so the password box is ready. Ctrl+Alt+End sends it by hand.
- **A new look**: a calmer window with a sidebar, monitors that look like monitors, and smoother switches. Saved layouts now take the lowest free number.

## 4.0.1

- Teams, Terminal and other programs that draw their own title bar can be moved by it.
- Hold Ctrl+Alt and drag to move any window from another PC, from anywhere in it.
- Typing in another PC's window always goes to that window, even if something else there steps in front.
- Ctrl, Shift and Alt work with the first click, and with scrolling over a window that isn't in front.
- Leaving with Alt+Tab no longer opens the other program's menu bar.
- Caps Lock and Num Lock stay in step between PCs.
- Emoji, dictation and text typed by password managers arrive.
- A busy program no longer slows the pointer down.
- Opening a window from Desk view gives it the keyboard straight away.

## 4.0.0

**Install this one by hand on every PC.** Versions before 4 can't update themselves or talk to this one. Your names, pairing code and layouts are kept.

- PCs on your Tailscale account connect by themselves, wherever they are.
- PCs with no cable to your monitors work too: open their whole screen on a monitor, or single windows and apps.
- Drag files between PCs: across the gap, into and out of another PC's windows, or onto a PC in the dock.
- The dock: rest the mouse on the top edge of a screen to reach every PC.
- Updates from inside the app. One click updates every connected PC.
- Windows from other PCs work well on slower links, with smooth scrolling.
- Shorter setup, and tips the first time.

## 3.0

- Desk view: every window and app from every PC on one picture of your monitors.
- Windows from another PC snap, resize and use the taskbar like local ones.
- New look.

## 2.0

- Drag windows between PCs.
- Layout picker, and a separate shortcut for each monitor.
- Copy and paste files and pictures.

## 1.0

- Switch monitors between PCs, with one keyboard and mouse.
