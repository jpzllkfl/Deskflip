# A layout that brings its programs along, on real Windows: save it, close one program and move another, press it, and all is as it was.
$ErrorActionPreference = 'Stop'
$dir = "$(Get-Location)/smoke-work"; New-Item $dir -ItemType Directory -Force | Out-Null; $env:DESKFLIP_DIR = $dir; $log = "$dir/deskflip.log"
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  public struct RECT { public int L, T, R, B; }
  delegate bool E(IntPtr h, IntPtr z);
  [DllImport("user32.dll")] static extern bool EnumWindows(E e, IntPtr z); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r); [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int t, bool p);
  public static IntPtr Find(string t) { IntPtr f = IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr z) { StringBuilder s = new StringBuilder(300); GetWindowText(h, s, 300); if (IsWindowVisible(h) && s.ToString().Contains(t)) { f = h; return false; } return true; }, IntPtr.Zero); return f; }
  public static string At(string t) { IntPtr h = Find(t); if (h == IntPtr.Zero) return "not open"; RECT r; GetWindowRect(h, out r); return r.L + "," + r.T + " " + (r.R - r.L) + "x" + (r.B - r.T); }
}
'@
$code = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes('TESTSTESTSTESTSTESTS'), $null, 'CurrentUser'))
Set-Content "$dir/deskflip.ini" "name = Test`r`nkeyboard_here = yes`r`ntips = no`r`nauto_update = no`r`npairing = $code`r`nscene.1 = Test"
function Do_($what) { & cmd /c "out\DeskFlipHand.exe /do $what 2>&1" }
function Wait_($what, $test) { foreach ($i in 1..40) { if (& $test) { return }; Start-Sleep 1 }; Get-Content $log; throw "Gave up waiting for: $what" }
try {
  Start-Process out/DeskFlip.exe; Start-Sleep 8
  Start-Process notepad; Start-Process charmap; Wait_ 'both programs' { [W]::Find('Notepad') -ne 0 -and [W]::Find('Character Map') -ne 0 }; Start-Sleep 3
  [W]::MoveWindow([W]::Find('Notepad'), 120, 90, 500, 380, $true) | Out-Null; [W]::MoveWindow([W]::Find('Character Map'), 260, 200, 480, 500, $true) | Out-Null; Start-Sleep 1
  $n = [W]::At('Notepad'); $c = [W]::At('Character Map'); "Notepad $n, Character Map $c"
  Do_ 'layout 1'; Start-Sleep 6; Do_ 'keep 1'; Wait_ 'the saving' { (Test-Path "$dir/workspaces.txt") -and (Get-Content "$dir/workspaces.txt").Count -ge 2 }; Get-Content "$dir/workspaces.txt"
  if ((Get-Content "$dir/workspaces.txt" -Raw) -match 'Untitled|Character Map') { throw 'A window title was written down' }
  Get-Process notepad*, Notepad* -ErrorAction SilentlyContinue | Stop-Process -Force; [W]::MoveWindow([W]::Find('Character Map'), 20, 20, 480, 500, $true) | Out-Null; Start-Sleep 2; "Then: Notepad $([W]::At('Notepad')), Character Map $([W]::At('Character Map'))"
  Do_ 'layout 1'; Wait_ 'everything back in place' { [W]::At('Notepad') -eq $n -and [W]::At('Character Map') -eq $c }; Start-Sleep 5
  "Back: Notepad $([W]::At('Notepad')), Character Map $([W]::At('Character Map'))"; if ([W]::At('Notepad') -ne $n) { throw 'Notepad did not stay' }
  'Workspaces work'
} finally { if (Test-Path $log) { Get-Content $log -Tail 25 }; Get-Process DeskFlip, DeskFlipHand, notepad, charmap -ErrorAction SilentlyContinue | Stop-Process -Force; Remove-Item "$dir/deskflip.ini" -ErrorAction SilentlyContinue }
