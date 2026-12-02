param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M2{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
Start-Sleep -Seconds 6
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=$wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1
function Click-El($el){
  $r=$el.Current.BoundingRectangle
  $x=[int]($r.X+$r.Width/2); $y=[int]($r.Y+$r.Height/2)
  [M2]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null; Start-Sleep -Milliseconds 400
  [M2]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 150
  [M2]::mouse_event(2,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60
  [M2]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
# pre-click title bar to focus (first click only activates)
$wr0=$mw.Current.BoundingRectangle
[M2]::SetCursorPos([int]($wr0.X+$wr0.Width/2),[int]($wr0.Y+12))|Out-Null;Start-Sleep -Milliseconds 150
[M2]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M2]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
Start-Sleep -Milliseconds 500
$nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords")))
Click-El $nav; Start-Sleep -Seconds 3
$dg2=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
if(-not $dg2){ Click-El $nav; Start-Sleep -Seconds 3 }
# select first data row
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
$row=$dg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataItem)))
if($row){
  try{$ip=$row.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern);$ip.Invoke()}catch{}
  try{$sp=$row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern);$sp.Select()}catch{}
  $r=$row.Current.BoundingRectangle
  [M2]::SetCursorPos([int]($r.X+100),[int]($r.Y+10))|Out-Null;Start-Sleep -Milliseconds 150
  [M2]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M2]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
Start-Sleep -Seconds 2
# screenshot window rect
$wr=$mw.Current.BoundingRectangle
$bmp=New-Object System.Drawing.Bitmap([int]$wr.Width,[int]$wr.Height)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen([int]$wr.X,[int]$wr.Y,0,0,$bmp.Size)
$bmp.Save("F:\Web Design\ID Card Tool\docs\redesign\shots\_dbg-banner.png")
Write-Host "saved shot; alive=$(-not $p.HasExited)"
