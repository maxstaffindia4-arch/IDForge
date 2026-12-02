$ErrorActionPreference='Continue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class U32 {
 [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h,int i,int v);
}
public struct POINT{public int X,Y;}
'@
$p=Get-Process IDForge | Select-Object -First 1
[U32]::ShowWindow($p.MainWindowHandle,3)|Out-Null
Start-Sleep -Milliseconds 300
[U32]::MoveWindow($p.MainWindowHandle,100,50,876,670,$true)|Out-Null
Start-Sleep -Milliseconds 800
$AE=[System.Windows.Automation.AutomationElement];$CT=[System.Windows.Automation.ControlType]
$root=$AE::FromHandle($p.MainWindowHandle)
$cond=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'NavRecords')),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::RadioButton)))
$nav=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
$r=$nav.Current.BoundingRectangle
$cx=[int]($r.X+$r.Width/2);$cy=[int]($r.Y+$r.Height/2)
# make any foreign window at click point click-through
$pt=New-Object POINT;$pt.X=$cx;$pt.Y=$cy
$wh=[U32]::WindowFromPoint($pt);$wpid=0;[U32]::GetWindowThreadProcessId($wh,[ref]$wpid)|Out-Null
if($wpid -ne $p.Id -and $wh -ne [IntPtr]::Zero){
  $ex=[U32]::GetWindowLong($wh,-20)
  [U32]::SetWindowLong($wh,-20,($ex -bor 0x80000 -bor 0x20))|Out-Null
  Write-Host "made foreign window $wh click-through"
}
[U32]::SetForegroundWindow($p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 400
# pre-click on title bar area to activate, then real click
[U32]::SetCursorPos($cx,30);Start-Sleep -m 150
[U32]::mouse_event(2,0,0,0,0);Start-Sleep -m 60;[U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Milliseconds 400
[U32]::SetCursorPos($cx,$cy);Start-Sleep -m 150
[U32]::mouse_event(2,0,0,0,0);Start-Sleep -m 60;[U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Milliseconds 1200
$condG=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'PageRecords')),(New-Object System.Windows.Automation.PropertyCondition($AE::IsOffscreenProperty,$false)))
$pg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condG)
if(-not $pg){$pg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'PageRecords')))}
$pr=$pg.Current.BoundingRectangle
Write-Host ("PageRecords y={0:F0} h={1:F0} bottom={2:F0}" -f $pr.Y,$pr.Height,($pr.Y+$pr.Height))
$sp=$null
try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)}catch{}
if($sp){
  Write-Host ("canV={0} v%={1:F1} view={2:F1}" -f $sp.Current.VerticallyScrollable,$sp.Current.VerticalScrollPercent,$sp.Current.VerticalViewSize)
  if($sp.Current.VerticallyScrollable){$sp.SetScrollPercent(-1,0);Start-Sleep -Milliseconds 500}
}else{Write-Host "no ScrollPattern"}
foreach($id in @('TxtSearch','LstRecords','BtnReprint','BtnReissue','BtnEditRec','BtnExportRec','BtnDeleteRec','LstHistory','TxtHistoryEmpty')){
  $el=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){
    $er=$el.Current.BoundingRectangle
    Write-Host ("{0,-16} y={1,5:F0} h={2,4:F0} bottom={3,5:F0} x={4,5:F0} w={5,4:F0}" -f $id,$er.Y,$er.Height,($er.Y+$er.Height),$er.X,$er.Width)
  }else{Write-Host "$id : NOT FOUND"}
}
$wr=$root.Current.BoundingRectangle
Write-Host ("Window bottom={0:F0}" -f ($wr.Y+$wr.Height))
