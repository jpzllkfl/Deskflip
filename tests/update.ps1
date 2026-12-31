# The whole update on real Windows, with a small local server standing in for GitHub:
# an old build finds a newer release, checks it, replaces itself and starts again.
$ErrorActionPreference = 'Stop'
$root = Get-Location; $dir = "$root/smoke-update"; $app = "$dir/app"; New-Item $app -ItemType Directory -Force | Out-Null
$new = [regex]::Match((Get-Content src/Update.cs -Raw), 'Version = "([\d.]+)"').Groups[1].Value
Compress-Archive out/DeskFlip.exe, out/DeskFlipHand.exe "$dir/DeskFlip.zip" -Force
$hash = (Get-FileHash "$dir/DeskFlip.zip" -Algorithm SHA256).Hash.ToLower()

# The old one: same source, lower number, pointed at the stand-in. Built once as it is and once asking for signatures,
# with a key made up on the spot.
$rsa = [Security.Cryptography.RSA]::Create(2048); $other = [Security.Cryptography.RSA]::Create(2048)
function Sign($key, $version, $sha) { [Convert]::ToBase64String($key.SignData([Text.Encoding]::UTF8.GetBytes("DeskFlip release`n$version`n$sha`n"), 'SHA256', [Security.Cryptography.RSASignaturePadding]::Pkcs1)) }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$opt = '/nologo', '/noconfig', '/unsafe+', '/platform:x64', '/target:winexe', '/define:UPDATETEST', '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Security.dll', '/r:System.IO.Compression.dll', '/r:System.ServiceProcess.dll', '/r:System.Xml.dll'
function Build($key) {
  $src = "$dir/src"; Remove-Item $src -Recurse -Force -ErrorAction SilentlyContinue; Copy-Item src $src -Recurse; Remove-Item "$app/*" -Recurse -Force -ErrorAction SilentlyContinue
  (Get-Content "$src/Update.cs" -Raw) -replace 'Version = "[\d.]+"', 'Version = "3.9.0"' -replace 'SignKey = ".*?";', "SignKey = `"$key`";" | Set-Content "$src/Update.cs"
  & $csc @opt /win32manifest:app.manifest "/out:$app\DeskFlip.exe" "$src\*.cs"; if ($LASTEXITCODE) { throw 'build' }
  & $csc @opt /win32manifest:hand.manifest "/out:$app\DeskFlipHand.exe" "$src\*.cs"; if ($LASTEXITCODE) { throw 'build' }
}

function Serve($digest, $sig, $early) {
  Start-Job -ArgumentList $dir, $new, $digest, $sig, $early {
    param($dir, $new, $digest, $sig, $early)
    $l = [Net.HttpListener]::new(); $l.Prefixes.Add('http://127.0.0.1:47899/'); $l.Start()
    $json = '[{"tag_name":"release","assets":[]},{"tag_name":"v0.1","assets":[]},{"tag_name":"v' + $new + '","draft":false,"prerelease":' + $(if ($early) { 'true' } else { 'false' }) + ',"assets":[{"name":"DeskFlip.zip","digest":"sha256:' + $digest + '","browser_download_url":"http://127.0.0.1:47899/DeskFlip.zip"}' + $(if ($sig) { ',{"name":"DeskFlip.zip.sig","digest":"","browser_download_url":"http://127.0.0.1:47899/DeskFlip.zip.sig"}' }) + ']}]'
    while ($true) {
      $c = $l.GetContext(); if ($c.Request.Url.AbsolutePath -eq '/stop') { $c.Response.Close(); $l.Stop(); return } $b = if ($c.Request.Url.AbsolutePath -like '*.zip') { [IO.File]::ReadAllBytes("$dir/DeskFlip.zip") } elseif ($c.Request.Url.AbsolutePath -like '*.sig') { [Text.Encoding]::ASCII.GetBytes($sig) } else { [Text.Encoding]::UTF8.GetBytes($json) }
      $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close()
    }
  }
}
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
$env:DESKFLIP_DIR = $dir; $log = "$dir/deskflip.log"
Set-Content "$dir/deskflip.ini" "name = Old`r`nkeyboard_here = yes`r`ntips = no`r`npairing = $code"
function Run($digest, $sig, $early) {
  Remove-Item $log -ErrorAction SilentlyContinue
  $job = Serve $digest $sig $early; Start-Sleep 4; Start-Process "$app/DeskFlip.exe" '/update'
  foreach ($i in 1..40) { Start-Sleep 1; if ((Test-Path $log) -and (Get-Content $log -Raw) -match 'Update: |signed yet|(?s)Updated from.*Started') { Start-Sleep 3; break } }
  try { Invoke-WebRequest http://127.0.0.1:47899/stop -TimeoutSec 5 | Out-Null } catch { }; Wait-Job $job -Timeout 10 | Out-Null; Stop-Job $job; Remove-Job $job -Force; Get-Content $log -Raw
}
function Stop-All { Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
function Refused($why, $digest, $sig, $says) {
  "--- $why must be refused"; $t = Run $digest $sig; $t; Stop-All
  if ($t -notmatch $says -or (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion -notlike '3.9*') { throw "It accepted: $why" }
}
function Accepted($what, $sig) {
  "--- $what"; $t = Run $hash $sig; $t
  $v = (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion; "On disk: $v"; Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Format-Table Id, Name, Path; Stop-All
  if ($t -notmatch 'Updated from 3\.9\.0' -or $t -notmatch "Started $([regex]::Escape($new))" -or $v -notlike "$new*") { throw 'It did not update itself' }
  if ((Get-Content "$dir/deskflip.ini" -Raw) -notmatch 'name = Old') { throw 'It lost its settings' }
}
try {
  Build ''
  Refused 'A download that does not match' ('0' * 64) '' "doesn't match"
  Accepted 'The real one, while signatures are not asked for' ''
  Build $rsa.ToXmlString($false)
  Refused 'A release with no signature' $hash '' "isn't signed yet"
  Refused "A release signed with someone else's key" $hash (Sign $other $new $hash) "isn't signed by"
  Refused 'A signature meant for another version' $hash (Sign $rsa '9.9.9' $hash) "isn't signed by"
  Accepted 'The one that is signed' (Sign $rsa $new $hash)
  Build ''
  '--- A test version, on a PC that did not ask for them'
  $t = Run $hash '' $true; $t; Stop-All
  if ($t -match 'Updated from' -or (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion -notlike '3.9*') { throw 'It took a test version nobody asked for' }
  '--- The same, on a PC with Try versions early on'
  Add-Content "$dir/deskflip.ini" 'test_versions = yes'; $t = Run $hash '' $true; $t
  if ($t -notmatch "Started $([regex]::Escape($new))") { throw 'It did not take the test version' }
  '--- And back again'
  $a = & cmd /c "`"$app\DeskFlipHand.exe`" /do undo 2>&1"; "It said: $a"
  foreach ($i in 1..30) { Start-Sleep 1; if ((Get-Content $log -Raw) -match '(?s)Went back from.*Started 3\.9\.0') { break } }
  $t = Get-Content $log -Raw; $t; Start-Sleep 2; $v = (Get-Item "$app/DeskFlip.exe").VersionInfo.FileVersion; "On disk: $v"; Stop-All
  if ($t -notmatch '(?s)Went back from.*Started 3\.9\.0' -or $v -notlike '3.9*') { throw 'It did not go back' }
  if ((Get-Content "$dir/deskflip.ini" -Raw) -notmatch "skip_version = $([regex]::Escape($new))") { throw 'It would install the same version again by itself' }
  "Updating works: 3.9.0 to $new, and back"
} finally {
  Get-Process DeskFlip, DeskFlipHand -ErrorAction SilentlyContinue | Stop-Process -Force
  Remove-Item "$dir/deskflip.ini" -ErrorAction SilentlyContinue
}
