# The installed copy keeps its settings where only administrators can change them, and brings the old ones along.
$ErrorActionPreference = 'Stop'; Remove-Item Env:DESKFLIP_DIR -ErrorAction SilentlyContinue
$old = "$env:APPDATA\DeskFlip"; $prog = "$env:ProgramFiles\DeskFlip"; New-Item $old, $prog -ItemType Directory -Force | Out-Null; Copy-Item out/DeskFlip.exe, out/DeskFlipHand.exe $prog
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
Set-Content "$old/deskflip.ini" "name = Mover`r`nkeyboard_here = yes`r`ntips = no`r`npairing = $code"
function Stop-All { Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
try {
  Start-Process "$prog/DeskFlip.exe"; Start-Sleep 14
  $new = "$prog\Settings\$([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"
  if (-not (Test-Path "$new/deskflip.ini") -or (Get-Content "$new/deskflip.ini" -Raw) -notmatch 'name = Mover') { throw 'The settings were not brought along' }
  if (Test-Path "$old/deskflip.ini") { throw 'The old settings are still there' }
  $who = (Get-Acl "$new/deskflip.ini").Access | ForEach-Object { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } | Sort-Object -Unique
  if (($who -join ' ') -ne 'S-1-5-18 S-1-5-32-544') { throw "Others can reach the settings: $who" }
  $p = Start-Process "$prog/DeskFlipHand.exe" '/do status' -Wait -PassThru -RedirectStandardOutput "$env:TEMP/said.txt"; if ($p.ExitCode -ne 0 -or (Get-Content "$env:TEMP/said.txt" -Raw) -notmatch 'Mover') { throw 'The command line did not reach it' }
  Stop-All; Start-Process "$prog/DeskFlip.exe" '/uninstall' -Wait; if (-not (Test-Path "$old/deskflip.ini")) { throw 'Uninstalling lost the settings' }
  'Settings are protected'
} finally { Stop-All; Remove-Item $prog, $old -Recurse -Force -ErrorAction SilentlyContinue }
