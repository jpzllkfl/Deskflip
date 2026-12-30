# Settings fixed by an administrator, in the registry, win over the settings file.
$ErrorActionPreference = 'Stop'
$key = 'HKLM:\SOFTWARE\Policies\DeskFlip'; New-Item $key -Force | Out-Null; Set-ItemProperty $key share_files 'no'; Set-ItemProperty $key history 0 -Type DWord; Set-ItemProperty $key name 'NotAllowed'
$dir = Join-Path (Get-Location) 'smoke-policy'; New-Item $dir -ItemType Directory -Force | Out-Null; $env:DESKFLIP_DIR = $dir
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
Set-Content "$dir/deskflip.ini" "name = Smoke`r`nkeyboard_here = yes`r`ntips = no`r`nshare_files = yes`r`nhistory = yes`r`npairing = $code"
Start-Process (Join-Path (Get-Location) 'out/DeskFlip.exe'); Start-Sleep 12; Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
$ini = Get-Content "$dir/deskflip.ini" -Raw; Remove-Item "$dir/deskflip.ini"; Remove-Item $key -Recurse
if ($ini -notmatch 'share_files = no' -or $ini -notmatch 'history = no') { throw 'The policy was ignored' }
if ($ini -notmatch 'name = Smoke') { throw 'A policy changed something it should not reach' }
'Policies work'
