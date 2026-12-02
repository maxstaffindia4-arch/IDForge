$ErrorActionPreference='Continue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class U32 {
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h,int i,int v);
}
public struct POINT{public int X,Y;}
public struct RECT{public int Left,Top,Right,Bottom;}
'@
$p=Get-Process IDForge | Select-Object -First 1
$AE=[System.Windows.Automation.AutomationElement];$CT=[System.Windows.Automation.ControlType]
$root=$AE::FromHandle($p.MainWindowHandle)
$cond=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'NavRecords')),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::RadioButton)))
$nav=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
if(-not $nav){Write-Host "NavRecords NOT FOUND";exit}
$r=$nav.Current.BoundingRectangle
$cx=[int]($r.X+$r.Width/2);$cy=[int]($r.Y+$r.Height/2)
Write-Host ("nav rect x={0:F0} y={1:F0} w={2:F0} h={3:F0} click={4},{5} selected={6}" -f $r.X,$r.Y,$r.Width,$r.Height,$cx,$cy,$nav.Current.IsSelected)
$wr=New-Object RECT;[U32]::GetWindowRect($p.MainWindowHandle,[ref]$wr)|Out-Null
Write-Host ("window {0},{1}-{2},{3}" -f $wr.Left,$wr.Top,$wr.Right,$wr.Bottom)
$pt=New-Object POINT;$pt.X=$cx;$pt.Y=$cy
$wh=[U32]::WindowFromPoint($pt);$wpid=0;[U32]::GetWindowThreadProcessId($wh,[ref]$wpid)|Out-Null
Write-Host "windowAtPoint hwnd=$wh pid=$wpid idforge=$($p.Id)"
if($wpid -ne $p.Id -and $wh -ne [IntPtr]::Zero){
  $ex=[U32]::GetWindowLong($wh,-20)
  [U32]::SetWindowLong($wh,-20,($ex -bor 0x80000 -bor 0x20))|Out-Null
  Write-Host "made $wh click-through"
}
[U32]::SetForegroundWindow($p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 500
Write-Host ("foreground check: " + [U32]::GetForegroundWindow())
[U32]::SetCursorPos($cx,65);Start-Sleep -m 150
[U32]::mouse_event(2,0,0,0,0);Start-Sleep -m 60;[U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Milliseconds 500
[U32]::SetCursorPos($cx,$cy);Start-Sleep -m 150
[U32]::mouse_event(2,0,0,0,0);Start-Sleep -m 60;[U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Milliseconds 1500
$nav2=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
Write-Host ("after click selected=" + $nav2.Current.IsSelected)
$pg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'PageRecords')))
$pr=$pg.Current.BoundingRectangle
Write-Host ("PageRecords y={0:F0} h={1:F0} offscreen={2}" -f $pr.Y,$pr.Height,$pg.Current.IsOffscreen)
