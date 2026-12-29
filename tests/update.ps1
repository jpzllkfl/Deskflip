# The whole update on real Windows, with a small local server standing in for GitHub:
# an old build finds a newer release, checks it, replaces itself and starts again.
$ErrorActionPreference = 'Stop'
$root = Get-Location; $dir = "$root/smoke-update"; $app = "$dir/app"; New-Item $app -ItemType Directory -Force | Out-Null
$new = [regex]::Match((Get-Content src/Update.cs -Raw), 'Version = "([\d.]+)"').Groups[1].Value
Compress-Archive out/DeskFlip.exe, out/DeskFlipHand.exe "$dir/DeskFlip.zip" -Force
$hash = (Get-FileHash "$dir/DeskFlip.zip" -Algorithm SHA256).Hash.ToLower()

# The old one: same source, lower number, pointed at the stand-in.
$src = "$dir/src"; Copy-Item src $src -Recurse
(Get-Content "$src/Update.cs" -Raw) -replace 'Version = "[\d.]+"', 'Version = "3.9.0"' | Set-Content "$src/Update.cs"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$opt = '/nologo', '/noconfig', '/unsafe+', '/platform:x64', '/target:winexe', '/define:UPDATETEST', '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Security.dll', '/r:System.IO.Compression.dll', '/r:System.ServiceProcess.dll'
& $csc @opt /win32manifest:app.manifest "/out:$app\DeskFlip.exe" "$src\*.cs"; if ($LASTEXITCODE) { throw 'build' }
& $csc @opt /win32manifest:hand.manifest "/out:$app\DeskFlipHand.exe" "$src\*.cs"; if ($LASTEXITCODE) { throw 'build' }

function Serve($digest) {
  Start-Job -ArgumentList $dir, $new, $digest {
    param($dir, $new, $digest)
    $l = [Net.HttpListener]::new(); $l.Prefixes.Add('http://127.0.0.1:47899/'); $l.Start()
    $json = '[{"tag_name":"release","assets":[]},{"tag_name":"v0.1","assets":[]},{"tag_name":"v' + $new + '","draft":false,"prerelease":false,"assets":[{"name":"DeskFlip.zip","digest":"sha256:' + $digest + '","browser_download_url":"http://127.0.0.1:47899/DeskFlip.zip"}]}]'
    while ($true) {
      $c = $l.GetContext(); $b = if ($c.Request.Url.AbsolutePath -like '*.zip') { [IO.File]::ReadAllBytes("$dir/DeskFlip.zip") } else { [Text.Encoding]::UTF8.GetBytes($json) }
      $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close()
    }
  }
}
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
$env:DESKFLIP_DIR = $dir; $log = "$dir/deskflip.log"
Set-Content "$dir/deskflip.ini" "name = Old`r`nkeyboard_here = yes`r`ntips = no`r`npairing = $code"
function Run($digest) {
  Remove-Item $log -ErrorAction SilentlyContinue
  $job = Serve $digest; Start-Sleep 4; Start-Process "$app/DeskFlip.exe" '/update'
  foreach ($i in 1..40) { Start-Sleep 1; if ((Test-Path $log) -and (Get-Content $log -Raw) -match 'Update: |(?s)Updated from.*Started') { Start-Sleep 3; break } }
  Stop-Job $job; Remove-Job $job -Force; Get-Content $log -Raw
}
try {
  '--- A download that does not match must be refused'
  $t = Run ('0' * 64); $t
  if ($t -notmatch "doesn't match" -or (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion -notlike '3.9*') { throw 'It accepted a bad download' }
  Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
  '--- The real one'
  $t = Run $hash; $t
  $v = (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion; "On disk: $v"; Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Format-Table Id, Name, Path
  if ($t -notmatch 'Updated from 3\.9\.0' -or $t -notmatch "Started $([regex]::Escape($new))" -or $v -notlike "$new*") { throw 'It did not update itself' }
  if ((Get-Content "$dir/deskflip.ini" -Raw) -notmatch 'name = Old') { throw 'It lost its settings' }
  "Updating works: 3.9.0 to $new"
} finally {
  Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force
  Remove-Item "$dir/deskflip.ini" -ErrorAction SilentlyContinue
}
