# Installs and uses DeskFlip the way a person would, with Defender's live protection on and every "attack surface reduction" rule a company can
# turn on in audit: nothing is blocked, but each rule that would have objected is listed.
$rules = @{
  '56a863a9-875e-4185-98a7-b882c64b5ce5' = 'Abuse of vulnerable drivers'; '7674ba52-37eb-4a4f-a9a1-f0f9a1619a2c' = 'Adobe Reader starting programs'; 'd4f940ab-401b-4efc-aadc-ad5f3c50688a' = 'Office starting programs'
  '9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2' = 'Stealing passwords from lsass'; 'be9ba2d9-53ea-4cdc-84e5-9b1eeee46550' = 'Programs from email'; '01443614-cd74-433a-b99e-2ecdc07bfc25' = 'Programs that are new, rare or not trusted'
  '5beb7efe-fd9a-4556-801d-275e5ffc04cc' = 'Obfuscated scripts'; 'd3e037e1-3eb8-44c8-a917-57927947596d' = 'Scripts starting downloads'; '3b576869-a4ec-4529-8536-b80a7769e899' = 'Office writing programs'
  '75668c1f-73b5-4cf0-bb93-3ecf5cb7cc84' = 'Office injecting code'; '26190899-1602-49e8-8b27-eb1d0a1ce869' = 'Outlook starting programs'; 'e6db77e5-3df2-4cf1-b95a-636979351e5b' = 'Staying on through WMI'
  'd1e49aac-8f56-4280-b9ba-993a6d77406c' = 'PsExec and WMI commands'; '33ddedf1-c6e0-47cb-833e-de6133960387' = 'Restarting in Safe Mode'; 'b2b3f03d-6a65-4f7b-a9c7-1c7ef74a9ba4' = 'Unsigned programs from USB'
  'c0033c00-d16d-4114-a5a0-dc9b3a7d2ceb' = 'Copied system tools'; '92e97fa1-2edf-4476-bdd6-9dd0b4dddc7b' = 'Office macros calling Windows'; 'c1db55ab-c21a-4637-bb3f-a12568109d35' = 'Ransomware behaviour'
}
Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableIOAVProtection $false -MAPSReporting Advanced -SubmitSamplesConsent SendSafeSamples -CloudBlockLevel High -PUAProtection Enabled -EnableNetworkProtection AuditMode
Set-MpPreference -AttackSurfaceReductionRules_Ids @($rules.Keys) -AttackSurfaceReductionRules_Actions @($rules.Keys | ForEach-Object { 'AuditMode' })
foreach ($p in (Get-MpPreference).ExclusionPath) { Remove-MpPreference -ExclusionPath $p -ErrorAction SilentlyContinue }
Start-Sleep 5; $s = Get-MpComputerStatus; "live protection $($s.RealTimeProtectionEnabled), behaviour $($s.BehaviorMonitorEnabled), rules on: $((Get-MpPreference).AttackSurfaceReductionRules_Ids.Count)"
if (-not $s.RealTimeProtectionEnabled) { "FAIL live protection won't turn on here, so this proves nothing"; exit 1 }
$from = Get-Date
# As downloaded, with the mark Windows puts on files from the internet
$d = Join-Path $env:RUNNER_TEMP 'Downloads'; New-Item $d -ItemType Directory -Force | Out-Null; $v = gh release view --json tagName --jq .tagName; gh release download $v -p DeskFlip.zip -D $d; Set-Content "$d\DeskFlip.zip" -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://github.com/"
Expand-Archive "$d\DeskFlip.zip" "$d\DeskFlip" -Force; Get-ChildItem "$d\DeskFlip" | ForEach-Object { Set-Content $_.FullName -Stream Zone.Identifier "[ZoneTransfer]`r`nZoneId=3" }
"installing $v"; cmd /c "echo. | `"$d\DeskFlip\Install.cmd`"" | Select-Object -Last 3; Start-Sleep 3; Get-Process DeskFlip* -ErrorAction SilentlyContinue | Stop-Process -Force
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData; $env:DESKFLIP_DIR = Join-Path $env:RUNNER_TEMP 'conf'; New-Item $env:DESKFLIP_DIR -ItemType Directory -Force | Out-Null
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser')); Set-Content "$env:DESKFLIP_DIR\deskflip.ini" "name = Test`r`nkeyboard_here = yes`r`ntips = no`r`nphone = yes`r`npairing = $code"
$exe = "$env:ProgramFiles\DeskFlip\DeskFlip.exe"; "installed: $(Test-Path $exe)"; Start-Process $exe; Start-Sleep 15
foreach ($c in 'status', 'shot', 'copy hello', 'history', 'find', 'desk') { $p = Start-Process $exe "/do $c" -PassThru; $p.WaitForExit(8000) | Out-Null; Start-Sleep 2 }
Start-Sleep 45; "still running: $([bool](Get-Process DeskFlip -ErrorAction SilentlyContinue))"; Get-Process DeskFlip* -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 5; $bad = 0
Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-Windows Defender/Operational'; StartTime = $from } -ErrorAction SilentlyContinue | Where-Object Id -in 1006, 1007, 1008, 1015, 1116, 1117, 1118, 1119, 1121, 1122, 1123, 1124, 1125, 1126 | Sort-Object TimeCreated | ForEach-Object {
  $x = [xml]$_.ToXml(); $h = @{}; $x.Event.EventData.Data | ForEach-Object { $h[$_.Name] = $_.'#text' }
  if ($_.Id -in 1121, 1122) { $all = ($h.Values -join ' '); $mine = $all -match 'DeskFlip|Install\.cmd'; "$(if ($mine) { 'RULE' } else { 'rule, not ours' }) $($rules[$h['ID'].ToLower()]): $($h['Path']) by $($h['Process Name'])" } else { "EVENT $($_.Id) $($h['Threat Name']) $($h['Path'])"; $bad++ }
}
"threats: $((Get-MpThreatDetection -ErrorAction SilentlyContinue | Where-Object InitialDetectionTime -gt $from | Measure-Object).Count)"
if ($bad) { exit 1 }
