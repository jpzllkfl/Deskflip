# Starts the real program on this PC with throwaway settings and checks that it comes up.
# -Update: the build must be an old version; it has to become the newest release by itself.
param([switch]$Update)
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Get-Location) 'smoke'; New-Item $dir -ItemType Directory -Force | Out-Null
$env:DESKFLIP_DIR = $dir
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
Set-Content "$dir/deskflip.ini" "name = Smoke`r`nkeyboard_here = yes`r`ntips = no`r`nphone = yes`r`npairing = $code"
$exe = Join-Path (Get-Location) 'out/DeskFlip.exe'
if ($Update) { Start-Process $exe '/update' } else { Start-Process $exe }
Start-Sleep $(if ($Update) { 75 } else { 20 })
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$bad = @(); function Check($what, $ok) { "$(if ($ok) { 'ok  ' } else { 'FAIL' }) $what"; if (-not $ok) { $script:bad += $what } }
if (-not $Update) {
  # The command line, against the running program
  function Do_($line) { $p = Start-Process $exe "/do $line" -Wait -PassThru -RedirectStandardOutput "$dir/said.txt"; [pscustomobject]@{ Code = $p.ExitCode; Said = (Get-Content "$dir/said.txt" -Raw) } }
  $r = Do_ 'status'; $r.Said; Check 'commands: status' ($r.Code -eq 0 -and ($r.Said | ConvertFrom-Json).name -eq 'Smoke')
  Check 'commands: nonsense is refused' ((Do_ 'nonsense').Code -eq 1)
  Do_ 'copy from a script' | Out-Null; Start-Sleep 2; Check 'commands: copy' ((Get-Clipboard) -eq 'from a script')
  Do_ 'shot' | Out-Null; Start-Sleep 2; Check 'commands: a picture of the screen' ([bool](Get-Clipboard -Format Image -ErrorAction SilentlyContinue) -or [bool](powershell -sta -command "Add-Type -A System.Windows.Forms; [Windows.Forms.Clipboard]::ContainsImage()" | Select-String True))
  # The phone page
  $u = 'http://127.0.0.1:47880'; function Code($s) { try { (Invoke-WebRequest @s -SkipHttpErrorCheck -TimeoutSec 10).StatusCode } catch { "$_" } }
  Check 'phone: the page loads' ((Code @{ Uri = $u }) -eq 200)
  Check 'phone: strangers can do nothing' ((Code @{ Uri = "$u/do"; Method = 'Post'; Body = 'lock' }) -eq 401)
  Check 'phone: a wrong code is refused' ((Code @{ Uri = "$u/pair"; Method = 'Post'; Body = 'abcdef' }) -eq 403)
  Check 'phone: other web pages are refused' ((Code @{ Uri = "$u/do"; Method = 'Post'; Body = 'lock'; Headers = @{ Origin = 'http://example.com' } }) -eq 403)
  Do_ 'history' | Out-Null; Start-Sleep 2; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $i = New-Object Drawing.Bitmap $b.Width, $b.Height; try { [Drawing.Graphics]::FromImage($i).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $i.Save("$dir/history.png") } catch { }
}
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
if ($bad) { throw "Failed: $($bad -join ', ')" }
if ($log -match 'Crash:|UI: ') { throw 'It hit an error' }
if (-not $log) { throw "It never wrote a log" }
if ($up -lt 1) { throw 'It stopped running' }
if ($Update) {
  $v = (Get-Item $exe).VersionInfo.FileVersion; "Now version $v"
  if ($log -notmatch 'Updated from 3\.9\.0' -or $v -like '3.9*') { throw 'It did not update itself' }
}
