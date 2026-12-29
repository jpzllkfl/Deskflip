# Starts the real program on this PC with throwaway settings and checks that it comes up.
# -Update: the build must be an old version; it has to become the newest release by itself.
param([switch]$Update)
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Get-Location) 'smoke'; New-Item $dir -ItemType Directory -Force | Out-Null
$env:DESKFLIP_DIR = $dir
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
Set-Content "$dir/deskflip.ini" "name = Smoke`r`nkeyboard_here = yes`r`ntips = no`r`npairing = $code"
$exe = Join-Path (Get-Location) 'out/DeskFlip.exe'
if ($Update) { Start-Process $exe '/update' } else { Start-Process $exe }
Start-Sleep $(if ($Update) { 75 } else { 20 })
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
try {
  $b = [Windows.Forms.SystemInformation]::VirtualScreen; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
  [Drawing.Graphics]::FromImage($i).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $i.Save("$dir/screen.png")
} catch { "No picture: $_" }
$log = if (Test-Path "$dir/deskflip.log") { Get-Content "$dir/deskflip.log" -Raw } else { "" }; $log
Get-Process DeskFlip -ErrorAction SilentlyContinue | ForEach-Object { "Window: " + $_.MainWindowTitle }
Get-Process DeskFlip*, DeskFlipHand* -ErrorAction SilentlyContinue | Sort-Object Id -Unique | Format-Table Id, Name, StartTime
$up = @(Get-Process DeskFlip -ErrorAction SilentlyContinue).Count
Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item "$dir/deskflip.ini"      # holds a pairing code
if ($log -match 'Crash:|UI: ') { throw 'It hit an error' }
if (-not $log) { throw "It never wrote a log" }
if ($up -lt 1) { throw 'It stopped running' }
if ($Update) {
  $v = (Get-Item $exe).VersionInfo.FileVersion; "Now version $v"
  if ($log -notmatch 'Updated from 3\.9\.0' -or $v -like '3.9*') { throw 'It did not update itself' }
}
