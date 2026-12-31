# Scans with the newest definitions and the cloud's opinion, and fails if anything is flagged.
$mp = (Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe" -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1).FullName
if (-not $mp) { $mp = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe" }
try { Set-MpPreference -MAPSReporting Advanced -SubmitSamplesConsent SendSafeSamples -CloudBlockLevel High -CloudExtendedTimeout 50 -PUAProtection Enabled -ErrorAction Stop } catch { "Settings: $_" }
& $mp -SignatureUpdate | Select-Object -Last 2
Get-MpComputerStatus | Format-List AMRunningMode, AMServiceEnabled, AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureVersion, AntivirusSignatureLastUpdated | Out-String
& $mp -ValidateMapsConnection | Select-Object -Last 2
$bad = @()
function Scan($what, $path) {
  $o = & $mp -Scan -ScanType 3 -File (Resolve-Path $path).Path -DisableRemediation 2>&1; $c = $LASTEXITCODE
  if ($o -match 'found no threats') { "ok   $what" } elseif ($c -eq 2) { "FLAG $what"; ($o | Select-String 'Threat|file ' | ForEach-Object { "       $($_.Line.Trim())" }); $script:bad += $what } else { "?    $what (code $c): $($o | Select-Object -Last 1)" }
}
# Can it find anything at all? Otherwise a clean result means nothing. This is the harmless test text every scanner knows.
$t = Join-Path $env:RUNNER_TEMP 'eicar.txt'; [IO.File]::WriteAllText($t, ('X5O!P%@AP[4\PZX54(P^)7CC)7}$' + 'EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*'))
$o = & $mp -Scan -ScanType 3 -File $t -DisableRemediation 2>&1; if ($LASTEXITCODE -eq 2) { 'ok   the scanner works' } else { "FAIL the scanner doesn't react to a known test file: $($o | Select-Object -Last 2)"; exit 1 }
Remove-Item $t -Force -ErrorAction SilentlyContinue
Scan 'this build: DeskFlip.exe' out/DeskFlip.exe; Scan 'this build: DeskFlipHand.exe' out/DeskFlipHand.exe; Scan 'this build: the camera part' out/DeskFlipCam.dll; Scan 'Install.cmd' Install.cmd; Scan 'Uninstall.cmd' Uninstall.cmd
foreach ($v in (gh release list -L 6 --json tagName --jq '.[].tagName')) { New-Item "rel/$v" -ItemType Directory -Force | Out-Null; gh release download $v -p DeskFlip.zip -D "rel/$v"; Scan "release $v" "rel/$v/DeskFlip.zip"; Expand-Archive "rel/$v/DeskFlip.zip" "rel/$v/x" -Force; Scan "release $v, unpacked and run from there" "rel/$v/x" }
if ($bad) { "FAIL flagged: $($bad -join ', ')"; exit 1 } else { 'Defender has no objection' }
