$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct R1{public int L,T,R,B;}
public struct P1{public int X,Y;}
public static class W4{
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out R1 r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref P1 p);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr i,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
}
'@
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-40fcd55d"
$proc=Start-Process "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe" -PassThru
Start-Sleep -Seconds 4
[W4]::ShowWindow($proc.MainWindowHandle,9)|Out-Null
[W4]::SetWindowPos($proc.MainWindowHandle,[IntPtr]::Zero,40,20,860,620,0x40)|Out-Null
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
function F([string]$aid,$t=[System.Windows.Automation.ControlType]::Button){
  $c=New-Object System.Windows.Automation.AndCondition(
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$aid)),
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,$t)))
  return $ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c)
}
# nav click via real mouse? try SelectionItem first to see if it navigates now
$nav=F "NavRecords" ([System.Windows.Automation.ControlType]::RadioButton)
$nr=$nav.Current.BoundingRectangle
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public static class M5{
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
'@
[M5]::SetForegroundWindow($proc.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 300
$cx=[int]($nr.X+$nr.Width/2); $cy=[int]($nr.Y+$nr.Height/2)
[M5]::SetCursorPos($cx,$cy)|Out-Null
Start-Sleep -Milliseconds 100
[M5]::mouse_event(2,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60; [M5]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
$grid=F "LstRecords" ([System.Windows.Automation.ControlType]::DataGrid)
Write-Host "grid after Select(): $([bool]$grid)"
if(-not $grid){ Write-Host "select did not navigate - need mouse"; }
# search Asha
$txt=F "TxtSearch" ([System.Windows.Automation.ControlType]::Edit)
if($txt){ $vp=$txt.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern); $vp.SetValue("Asha"); Start-Sleep -Milliseconds 900 }
# select first row via SelectionItem
if($grid){
  $item=$grid.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
  Write-Host "row item: $([bool]$item)"
  if($item){
    try{$sip=$item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern); if($sip){$sip.Select(); Write-Host "row selected via UIA"}else{Write-Host "no selitem pattern"}}catch{Write-Host "selitem err: $_"}
  }
  Start-Sleep -Seconds 1
}
# dump pane buttons
foreach($b in @("BtnReprint","BtnReissue","BtnEditRec","BtnExportRec","BtnDeleteRec","BtnEditPhotoCard")){
  $el=F $b
  if($el){ $r=$el.Current.BoundingRectangle
    Write-Host ("{0} en={1} off={2} rect={3},{4} {5}x{6}" -f $b,$el.Current.IsEnabled,$el.Current.IsOffscreen,[int]$r.X,[int]$r.Y,[int]$r.Width,[int]$r.Height)
  } else { Write-Host "$b MISSING" }
}
$page=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'PageRecords')))
if($page){$pr=$page.Current.BoundingRectangle;Write-Host ("PageRecords rect={0},{1} {2}x{3}" -f [int]$pr.X,[int]$pr.Y,[int]$pr.Width,[int]$pr.Height)}
$del=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'BtnDeleteRec')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)))))
if($del){$dr=$del.Current.BoundingRectangle;Write-Host ("Delete en={0} off={1} rect={2},{3} {4}x{5}" -f $del.Current.IsEnabled,$del.Current.IsOffscreen,[int]$dr.X,[int]$dr.Y,[int]$dr.Width,[int]$dr.Height)}
$cr=New-Object R1; [W4]::GetClientRect($proc.MainWindowHandle,[ref]$cr)|Out-Null
$pt=New-Object P1; [W4]::ClientToScreen($proc.MainWindowHandle,[ref]$pt)|Out-Null
Write-Host ("client bottom={0} size={1}x{2}" -f ($pt.Y+$cr.B),$cr.R,$cr.B)
Stop-Process -Id $proc.Id -Force
