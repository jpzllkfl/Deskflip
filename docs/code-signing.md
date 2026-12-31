# Code signing policy

Status: applying to the [SignPath Foundation](https://signpath.org). Until that's done, DeskFlip's Windows programs aren't code-signed, and Windows may warn about an unknown publisher.

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

| Role | Who | May |
|---|---|---|
| Author, reviewer | [jpzllkfl](https://github.com/jpzllkfl) | Change the source, and review changes from others |
| Approver | [jpzllkfl](https://github.com/jpzllkfl) | Approve each release for signing |

Everyone with a role uses two-step sign-in on GitHub and SignPath.

**What gets signed:** `DeskFlip.exe`, `DeskFlipHand.exe` and `DeskFlipCam.dll`, built from this repository by [the Build workflow](../.github/workflows/build.yml) on GitHub's own machines. Nothing else, and nothing built on somebody's PC. Each release is approved by hand.

**Checking a download yourself:** GitHub keeps a signed record of which commit each file was built from.

```
gh attestation verify DeskFlip.zip --repo jpzllkfl/Deskflip
```

## Privacy

DeskFlip will not transfer any information to other networked systems unless you ask it to. It talks to your own PCs, the ones you've allowed, and to nobody else. There's no account, no cloud service and no usage tracking. The one exception is the update check, which asks GitHub for the list of releases. GitHub sees your network address then, as with any visit. Turn it off with **Update by itself** in Settings.

## What it changes on a PC

Installing copies the program to Program Files, adds a firewall rule for your own network and Tailscale, and starts DeskFlip when you sign in. **Unlock from other PCs** adds a Windows service, and **Camera** adds a virtual camera, both only if you switch them on. `Uninstall.cmd` removes all of it.
