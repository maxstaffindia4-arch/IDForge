# Try posting WM_LBUTTONDOWN/UP to the main hwnd at a UIA element's position.
param([string]$Aid = "NavRecords")
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct SPT { public int X, Y; }
public static class U {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref SPT p);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref SPT p);
}
'@
$p = Get-Process IDForge | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no IDForge"; exit 1 }
$hw = $p.MainWindowHandle
$root = [System.Windows.Automation.AutomationElement]::FromHandle($hw)
$el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Aid)))
if (-not $el) { Write-Output "$Aid not found"; exit 1 }
$r = $el.Current.BoundingRectangle
$cx = [int]($r.X + $r.Width/2); $cy = [int]($r.Y + $r.Height/2)
$pt = New-Object SPT; $pt.X = $cx; $pt.Y = $cy
[U]::ScreenToClient($hw, [ref]$pt) | Out-Null
$lp = [IntPtr](($pt.Y -shl 16) -bor ($pt.X -band 0xFFFF))
Write-Output "click client $($pt.X),$($pt.Y) screen $cx,$cy"
# activate first
[U]::PostMessage($hw, 0x0021, [IntPtr]1, $lp) | Out-Null   # WM_MOUSEACTIVATE HTCLIENT
Start-Sleep -Milliseconds 100
[U]::PostMessage($hw, 0x0200, [IntPtr]::Zero, $lp) | Out-Null   # WM_MOUSEMOVE
Start-Sleep -Milliseconds 80
[U]::PostMessage($hw, 0x0201, [IntPtr]1, $lp) | Out-Null      # WM_LBUTTONDOWN MK_LBUTTON
Start-Sleep -Milliseconds 80
[U]::PostMessage($hw, 0x0202, [IntPtr]::Zero, $lp) | Out-Null # WM_LBUTTONUP
Start-Sleep -Milliseconds 1200
$pg = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PageRecords')))
$pgs = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PageSettings')))
Write-Output "PageRecords=$(if($pg){'yes off=' + $pg.Current.IsOffscreen}else{'no'}) PageSettings=$(if($pgs){'yes off=' + $pgs.Current.IsOffscreen}else{'no'})"
