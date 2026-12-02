$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class U32 {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr i, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, IntPtr e);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
public struct RECT { public int Left,Top,Right,Bottom; }
public struct POINT { public int X,Y; }
'@
$dataDir = 'C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-98d8db66'
$psi = New-Object System.Diagnostics.ProcessStartInfo 'F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe'
$psi.UseShellExecute = $false
$psi.EnvironmentVariables['IDFORGE_DATA_DIR'] = $dataDir
$p = [System.Diagnostics.Process]::Start($psi)
for ($i=0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -m 500; $p.Refresh() }
Start-Sleep -Seconds 3
[U32]::SetWindowPos($p.MainWindowHandle,[IntPtr]::Zero,60,40,1280,800,0x0040) | Out-Null
Start-Sleep -Milliseconds 800
$rc = New-Object RECT
[U32]::GetWindowRect($p.MainWindowHandle,[ref]$rc) | Out-Null
Write-Output ("window rect: {0},{1}-{2},{3}" -f $rc.Left,$rc.Top,$rc.Right,$rc.Bottom)
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$root=$AE::FromHandle($p.MainWindowHandle)
$cond=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'NavRecords')),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::RadioButton)))
$nav=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
$r=$nav.Current.BoundingRectangle
$cx=[int]($r.X+$r.Width/2); $cy=[int]($r.Y+$r.Height/2)
Write-Output ("nav rect: $r  click at $cx,$cy")
# what window is at that point?
$pt = New-Object POINT; $pt.X=$cx; $pt.Y=$cy
$wh = [U32]::WindowFromPoint($pt)
$wpid=0; [U32]::GetWindowThreadProcessId($wh,[ref]$wpid) | Out-Null
Write-Output ("window at point: hwnd=$wh pid=$wpid (idforge pid=$($p.Id))")
[U32]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
[U32]::SetWindowPos($p.MainWindowHandle,[IntPtr](-1),0,0,0,0,0x13) | Out-Null
Start-Sleep -Milliseconds 300
[U32]::SetCursorPos($cx,$cy); Start-Sleep -m 200
[U32]::mouse_event(2,0,0,0,0); Start-Sleep -m 60; [U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Seconds 2
$nav2=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
Write-Output ("nav IsSelected/check: " + $nav2.Current.IsSelected)
$condG=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'LstRecords')),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
$dg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condG)
Write-Output ("grid: " + ($dg -ne $null))
$p | Stop-Process -Force
