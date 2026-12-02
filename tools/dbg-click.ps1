param([string]$DataDir = "C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-f8f12c77")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -AssemblyName WindowsBase
Add-Type -ReferencedAssemblies UIAutomationClient,UIAutomationTypes,WindowsBase -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public struct LLPOINT { public int X,Y; }
public static class LL {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, IntPtr e);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(LLPOINT p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr ins, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    public struct RECT { public int Left,Top,Right,Bottom; }
    public const uint LEFTDOWN=0x02, LEFTUP=0x04;
}
'@
$exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR = $DataDir
$proc = Start-Process $exe -PassThru
Start-Sleep -Seconds 4
$hwnd = $proc.MainWindowHandle
Write-Host "hwnd=$hwnd title=$($proc.MainWindowTitle) iconic=$([LL]::IsIconic($hwnd))"
$wr = New-Object LL+RECT
[LL]::GetWindowRect($hwnd,[ref]$wr) | Out-Null
Write-Host ("winrect {0},{1}-{2},{3}" -f $wr.Left,$wr.Top,$wr.Right,$wr.Bottom)

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')
$nav = $ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
if (-not $nav) { Write-Host 'NavRecords NOT FOUND'; exit 1 }
$r = $nav.Current.BoundingRectangle
$x=[int]($r.X+$r.Width/2); $y=[int]($r.Y+$r.Height/2)
Write-Host ("nav rect {0},{1} {2}x{3} -> click {4},{5}" -f [int]$r.X,[int]$r.Y,[int]$r.Width,[int]$r.Height,$x,$y)
$pt = New-Object LLPOINT; $pt.X=$x; $pt.Y=$y
$wh=[LL]::WindowFromPoint($pt); $wpid=0; [LL]::GetWindowThreadProcessId($wh,[ref]$wpid)|Out-Null
Write-Host "windowfrompoint hwnd=$wh pid=$wpid appid=$($proc.Id)"
$el = [System.Windows.Automation.AutomationElement]::FromPoint((New-Object System.Windows.Point($x,$y)))
Write-Host ("frompoint: {0} / {1} aid={2}" -f $el.Current.ControlType.ProgrammaticName,$el.Current.Name,$el.Current.AutomationId)
# check for modal-ish top windows of this process
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wc = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
foreach($w in $wins){ Write-Host ("topwin: '{0}' aid={1} rect={2},{3} {4}x{5}" -f $w.Current.Name,$w.Current.AutomationId,[int]$w.Current.BoundingRectangle.X,[int]$w.Current.BoundingRectangle.Y,[int]$w.Current.BoundingRectangle.Width,[int]$w.Current.BoundingRectangle.Height) }
# raise + click
[LL]::SetForegroundWindow($hwnd)|Out-Null
[LL]::SetWindowPos($hwnd,[IntPtr](-1),0,0,0,0,0x13)|Out-Null
Start-Sleep -Milliseconds 400
$pt2 = New-Object LLPOINT; $pt2.X=$x; $pt2.Y=$y
$wh2=[LL]::WindowFromPoint($pt2); $wpid2=0; [LL]::GetWindowThreadProcessId($wh2,[ref]$wpid2)|Out-Null
Write-Host "after raise: hwnd=$wh2 pid=$wpid2"
[LL]::SetCursorPos($x,$y)|Out-Null
Start-Sleep -Milliseconds 100
[LL]::mouse_event([LL]::LEFTDOWN,0,0,0,[IntPtr]::Zero)
Start-Sleep -Milliseconds 60
[LL]::mouse_event([LL]::LEFTUP,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
$cond2 = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')
$grid = $ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond2)
Write-Host "grid after click: $([bool]$grid)"
Write-Host "title now: $($proc.MainWindowTitle)"
Stop-Process -Id $proc.Id -Force
