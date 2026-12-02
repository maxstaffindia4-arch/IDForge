$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;using System.Text;
public struct PT9{public int X,Y;}
public struct R9{public int L,T,R,B;}
public static class W9{
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr i,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT9 p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb,IntPtr l);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId2(IntPtr h,out uint pid);
 public delegate bool EnumProc(IntPtr h,IntPtr l);
}
'@
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-37293920"
$proc=Start-Process "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe" -PassThru
Start-Sleep -Seconds 5
Write-Host "responding=$($proc.Responding) title=$($proc.MainWindowTitle) hwnd=$($proc.MainWindowHandle)"
[W9]::ShowWindow($proc.MainWindowHandle,9)|Out-Null
[W9]::SetWindowPos($proc.MainWindowHandle,[IntPtr]::Zero,40,20,860,620,0x40)|Out-Null
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
$nav=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')))
$nr=$nav.Current.BoundingRectangle
$cx=[int]($nr.X+$nr.Width/2); $cy=[int]($nr.Y+$nr.Height/2)
Write-Host ("nav rect {0},{1} {2}x{3} click {4},{5}" -f [int]$nr.X,[int]$nr.Y,[int]$nr.Width,[int]$nr.Height,$cx,$cy)
$pt=New-Object PT9; $pt.X=$cx; $pt.Y=$cy
$wh=[W9]::WindowFromPoint($pt); $wpid=0; [W9]::GetWindowThreadProcessId($wh,[ref]$wpid)|Out-Null
$cn=New-Object System.Text.StringBuilder 256; $wt=New-Object System.Text.StringBuilder 256
[W9]::GetClassName($wh,$cn,256)|Out-Null; [W9]::GetWindowText($wh,$wt,256)|Out-Null
Write-Host ("at point: hwnd={0} pid={1} class={2} text={3} appid={4} mainhwnd={5}" -f $wh,$wpid,$cn,$wt,$proc.Id,$proc.MainWindowHandle)
# all top-level windows of app process
$wins=@()
$cb=[W9+EnumProc]{ param($h,$l)
  $p=0; [W9]::GetWindowThreadProcessId($h,[ref]$p)|Out-Null
  if($p -eq $proc.Id -and [W9]::IsWindowVisible($h)){ $script:wins += $h }
  return $true }
[W9]::EnumWindows($cb,[IntPtr]::Zero)|Out-Null
foreach($h in $wins){
  $cn2=New-Object System.Text.StringBuilder 256;$wt2=New-Object System.Text.StringBuilder 256
  [W9]::GetClassName($h,$cn2,256)|Out-Null;[W9]::GetWindowText($h,$wt2,256)|Out-Null
  Write-Host ("appwin hwnd={0} class={1} text={2}" -f $h,$cn2,$wt2)
}
# real click on nav
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public static class M9{
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a,uint b,bool c);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
}
'@
$fg=[M9]::GetForegroundWindow(); $fgp=0; [M9]::GetWindowThreadProcessId($fg,[ref]$fgp)|Out-Null
$ap=0; $at=[M9]::GetWindowThreadProcessId($proc.MainWindowHandle,[ref]$ap)|Out-Null
Write-Host ("fg hwnd={0} pid={1} appThread={2} fgThread={3}" -f $fg,$fgp,$at,$fgp)
[M9]::AttachThreadInput($at,$fgp,$true)|Out-Null
[M9]::SetForegroundWindow($proc.MainWindowHandle)|Out-Null
[M9]::BringWindowToTop($proc.MainWindowHandle)|Out-Null
[M9]::ShowWindow($proc.MainWindowHandle,5)|Out-Null
[M9]::AttachThreadInput($at,$fgp,$false)|Out-Null
Start-Sleep -Milliseconds 500
Write-Host ("now fg=" + [M9]::GetForegroundWindow() + " app=" + $proc.MainWindowHandle)
[M9]::SetCursorPos($cx,$cy)|Out-Null
Start-Sleep -Milliseconds 150
[M9]::mouse_event(2,0,0,0,[IntPtr]::Zero);Start-Sleep -Milliseconds 80;[M9]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
Write-Host "title after click: $($proc.MainWindowTitle)"
$grid=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataGrid)))))
Write-Host "grid: $([bool]$grid)"
# where did cursor actually go / what is under point now
$pt2=New-Object PT9; $pt2.X=$cx; $pt2.Y=$cy
$wh2=[W9]::WindowFromPoint($pt2)
Write-Host "still at point hwnd=$wh2"
Stop-Process -Id $proc.Id -Force
