$ErrorActionPreference = 'Stop'
dotnet build tests/webapp -c Release -v q -o webout; if ($LASTEXITCODE) { exit 1 }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /noconfig /unsafe+ /platform:x64 /target:exe /main:DeskFlip.WebTest /out:webout\WebTest.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.ServiceProcess.dll /r:System.Xml.dll 'src\*.cs' tests\WebTest.cs; if ($LASTEXITCODE) { exit 1 }
$f = "$pwd\handle.txt"; $p = Start-Process webout/WebApp.exe "`"$f`"" -PassThru
foreach ($i in 1..60) { if (Test-Path $f) { break }; Start-Sleep 1 }
try { ./webout/WebTest.exe (Get-Content $f); if ($LASTEXITCODE) { exit 1 } } finally { Stop-Process $p -Force -ErrorAction SilentlyContinue }
