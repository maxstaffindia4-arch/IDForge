param([int]$X = 700, [int]$Y = 400)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct PT { public int X, Y; }
public static class M {
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out PT p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, IntPtr e);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
}
'@
$pt = New-Object PT
$ok1 = [M]::GetCursorPos([ref]$pt)
Write-Output "GetCursorPos ok=$ok1 pos=$($pt.X),$($pt.Y) err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
$p = Get-Process IDForge -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output "no IDForge"; exit }
if ([M]::IsIconic($p.MainWindowHandle)) { [M]::ShowWindow($p.MainWindowHandle,9)|Out-Null; Start-Sleep -m 300 }
$fg = [M]::SetForegroundWindow($p.MainWindowHandle)
Write-Output "SetForegroundWindow=$fg err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error()) fg=$([M]::GetForegroundWindow())"
Start-Sleep -m 400
$ok2 = [M]::SetCursorPos($X,$Y)
Write-Output "SetCursorPos($X,$Y) ok=$ok2 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
[M]::mouse_event(0x02,0,0,0,[IntPtr]::Zero); Start-Sleep -m 60
[M]::mouse_event(0x04,0,0,0,[IntPtr]::Zero)
$pt2 = New-Object PT
[M]::GetCursorPos([ref]$pt2) | Out-Null
Write-Output "cursor now $($pt2.X),$($pt2.Y)"
