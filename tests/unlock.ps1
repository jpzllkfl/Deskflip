# See UnlockTest.cs. Refuses to run anywhere but a GitHub build machine, because it changes the user's password.
param([switch]$Door)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only for a throwaway machine' }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $d = "$env:ProgramFiles\DeskFlipTest"; New-Item $d -ItemType Directory -Force | Out-Null
& $csc /nologo /noconfig /unsafe+ /platform:x64 /target:winexe $(if ($Door) { '/define:UNLOCKTEST' } else { '/define:X' }) /main:DeskFlip.UnlockTest /win32manifest:app.manifest "/out:$d\UnlockTest.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.ServiceProcess.dll /r:System.Xml.dll 'src\*.cs' tests\UnlockTest.cs
if ($LASTEXITCODE) { throw 'build' }
$pw = 'Aa1' + -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 14 | ForEach-Object { [char]$_ }); "::add-mask::$pw"
net user $env:USERNAME $pw | Out-Null; $env:TEST_PASSWORD = $pw
"User $env:USERNAME, session $((Get-Process -Id $PID).SessionId)"; query session 2>$null
$log = "$pwd\unlock.txt"; $p = Start-Process "$d\UnlockTest.exe" "`"$log`"$(if ($Door) { ' door' })" -PassThru
if (-not $p.WaitForExit(200000)) { $p.Kill(); 'It hung' }
Get-Content $log; Get-EventLog Application -Source DeskFlipUnlock -Newest 5 -ErrorAction SilentlyContinue | Format-List Message
if ((Get-Content $log -Raw) -notmatch $(if ($Door) { 'Signing in after a restart works' } else { 'Unlocking works' })) { exit 1 }
exit 0
