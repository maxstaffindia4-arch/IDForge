param([string]$DataDir = "C:\Web Design\ID Card Tool\publish\idforge")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct LLPT{public int X,Y;}
public static class DL {
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(LLPT p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr ins,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h,int i,int v);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
}
'@
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-f8f12c77"
$proc=Start-Process $exe -PassThru
Start-Sleep -Seconds 4
$hwnd=$proc.MainWindowHandle
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$nav=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')))
$r=$nav.Current.BoundingRectangle; $x=[int]($r.X+$r.Width/2); $y=[int]($r.Y+$r.Height/2)
$pt=New-Object LLPT; $pt.X=$x; $pt.Y=$y
$wh=[DL]::WindowFromPoint($pt); $wpid=0; [DL]::GetWindowThreadProcessId($wh,[ref]$wpid)|Out-Null
$ex=[DL]::GetWindowLong($wh,-20); Write-Host ("covering hwnd={0} pid={1} exstyle=0x{2:X8}" -f $wh,$wpid,$ex)
# try hiding known overlay hwnds outright
foreach($oh in @(133448,133474)){
  $r=[DL]::ShowWindow([IntPtr]$oh,0)
  Write-Host "hide $oh -> $r"
}
Start-Sleep -Milliseconds 400
for($i=0;$i -lt 12;$i++){
  [DL]::SetForegroundWindow($hwnd)|Out-Null
  [DL]::SetWindowPos($hwnd,[IntPtr](-1),0,0,0,0,0x13)|Out-Null
  Start-Sleep -Milliseconds 200
  $wh2=[DL]::WindowFromPoint($pt); $wpid2=0; [DL]::GetWindowThreadProcessId($wh2,[ref]$wpid2)|Out-Null
  Write-Host ("i={0} hwnd={1} pid={2} appid={3}" -f $i,$wh2,$wpid2,$proc.Id)
  if($wpid2 -eq $proc.Id){break}
  if($wh2 -ne [IntPtr]::Zero){
    $ok=[DL]::SetWindowPos($wh2,[IntPtr](-2),0,0,0,0,0x13)
    $hid=[DL]::ShowWindow($wh2,0)
    Write-Host "  demote $wh2 -> $ok hide -> $hid"
  }
}
[DL]::SetCursorPos($x,$y)|Out-Null
Start-Sleep -Milliseconds 80
[DL]::mouse_event(0x02,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60; [DL]::mouse_event(0x04,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
$grid=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')))
Write-Host "grid: $([bool]$grid) title=$($proc.MainWindowTitle)"
Stop-Process -Id $proc.Id -Force
