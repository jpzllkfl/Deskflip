# Changelog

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
