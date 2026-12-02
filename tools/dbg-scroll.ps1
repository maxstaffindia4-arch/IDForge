$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct R2{public int L,T,R,B;}
public struct P2{public int X,Y;}
public static class W6{
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr i,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out R2 r);
 [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h,ref P2 p);
}
'@
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-87a2a677"
$proc=Start-Process "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe" -PassThru
Start-Sleep -Seconds 4
[W6]::ShowWindow($proc.MainWindowHandle,9)|Out-Null
[W6]::SetWindowPos($proc.MainWindowHandle,[IntPtr]::Zero,40,20,860,620,0x40)|Out-Null
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
$nav=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')))
$nr=$nav.Current.BoundingRectangle
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct PT7{public int X,Y;}
public static class M7{
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT7 p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll",SetLastError=true)] public static extern int SetWindowLong(IntPtr h,int i,int v);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr i,int x,int y,int cx,int cy,uint f);
}
'@
for($t=0;$t -lt 4;$t++){
[M7]::SetForegroundWindow($proc.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 300
$nr=$nav.Current.BoundingRectangle
$cx=[int]($nr.X+$nr.Width/2); $cy=[int]($nr.Y+$nr.Height/2)
$pt7=New-Object PT7; $pt7.X=$cx; $pt7.Y=$cy
$wh7=[M7]::WindowFromPoint($pt7); $wp7=0; [M7]::GetWindowThreadProcessId($wh7,[ref]$wp7)|Out-Null
if($wp7 -ne $proc.Id -and $wh7 -ne [IntPtr]::Zero){
  $ex7=[M7]::GetWindowLong($wh7,-20)
  if($ex7 -ge 0){ [M7]::SetWindowLong($wh7,-20,($ex7 -bor 0x00080020))|Out-Null; [M7]::SetWindowPos($wh7,[IntPtr]::Zero,0,0,0,0,0x27)|Out-Null }
  [M7]::SetWindowPos($wh7,[IntPtr](-2),0,0,0,0,0x13)|Out-Null
}
[M7]::SetCursorPos($cx,$cy)|Out-Null
Start-Sleep -Milliseconds 100
[M7]::mouse_event(2,0,0,0,[IntPtr]::Zero);Start-Sleep -Milliseconds 60;[M7]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
$g0=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataGrid)))))
if($g0){break}
Write-Host "nav retry $t"
}
$page=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'PageRecords')))
Write-Host "page found: $([bool]$page) type=$($page.Current.ControlType.ProgrammaticName)"
if($page){
  try{$sp=$page.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern); Write-Host "ScrollPattern: $([bool]$sp) vpercent=$($sp.Current.VerticalScrollPercent) vview=$($sp.Current.VerticallyScrollable)"}catch{Write-Host "no scrollpattern: $_"}
  # also dump delete button + any scrollbars in whole window
  $del=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'BtnDeleteRec')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)))))
  if($del){$dr=$del.Current.BoundingRectangle;Write-Host ("BtnDeleteRec en={0} off={1} rect={2},{3} {4}x{5}" -f $del.Current.IsEnabled,$del.Current.IsOffscreen,[int]$dr.X,[int]$dr.Y,[int]$dr.Width,[int]$dr.Height)}
  $pr=$page.Current.BoundingRectangle; Write-Host ("PageRecords rect={0},{1} {2}x{3}" -f [int]$pr.X,[int]$pr.Y,[int]$pr.Width,[int]$pr.Height)
  $bars=$ae.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ScrollBar)))
  Write-Host "scrollbars under page: $($bars.Count)"
  foreach($b in $bars){ $br=$b.Current.BoundingRectangle; Write-Host ("  bar[{0}] rect={1},{2} {3}x{4} name={5}" -f $b.Current.ControlType.ProgrammaticName,[int]$br.X,[int]$br.Y,[int]$br.Width,[int]$br.Height,$b.Current.Name) }
}
# now filter + select a row, remeasure
$txt=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'TxtSearch')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Edit)))))
if($txt){$vp=$txt.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern);$vp.SetValue("Asha");Start-Sleep -Milliseconds 900}
$grid=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataGrid)))))
$item=$grid.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
if($item){try{$sip=$item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern);if($sip){$sip.Select()}}catch{}}
Start-Sleep -Seconds 2
$del2=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'BtnDeleteRec')),(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)))))
if($del2){$dr=$del2.Current.BoundingRectangle;Write-Host ("AFTER SELECT Delete en={0} off={1} rect={2},{3} {4}x{5}" -f $del2.Current.IsEnabled,$del2.Current.IsOffscreen,[int]$dr.X,[int]$dr.Y,[int]$dr.Width,[int]$dr.Height)}
$pr2=$page.Current.BoundingRectangle; Write-Host ("PageRecords now rect={0},{1} {2}x{3}" -f [int]$pr2.X,[int]$pr2.Y,[int]$pr2.Width,[int]$pr2.Height)
foreach($aid in @("PnlRecDetail","BtnReprint","BtnDeleteRec","ImgRecPreview","LstHistory","DtlDetails","PnlEditBanner")){
  $e2=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$aid)))
  if($e2){$e2r=$e2.Current.BoundingRectangle;Write-Host ("{0} rect={1},{2} {3}x{4} off={5}" -f $aid,[int]$e2r.X,[int]$e2r.Y,[int]$e2r.Width,[int]$e2r.Height,$e2.Current.IsOffscreen)}else{Write-Host "$aid missing"}
}
try{$sp2=$page.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern);Write-Host "scroll vview=$($sp2.Current.VerticallyScrollable) pct=$($sp2.Current.VerticalScrollPercent)"}catch{}
Stop-Process -Id $proc.Id -Force
