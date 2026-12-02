Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=$wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1
function Click-El($el){
  $r=$el.Current.BoundingRectangle
  $x=[int]($r.X+$r.Width/2); $y=[int]($r.Y+$r.Height/2)
  [M]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null; Start-Sleep -Milliseconds 400
  [M]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 150
  [M]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60
  [M]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero)
}
$nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords")))
if(-not $nav){Write-Host "no NavRecords";exit 1}
Click-El $nav
Start-Sleep -Seconds 2
# verify grid exists
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
Write-Host "datagrid found: $([bool]$dg)"
if($dg){
  try{$sp=$dg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    for($i=0;$i -lt 12;$i++){$sp.Scroll([System.Windows.Automation.ScrollAmount]::LargeIncrement,[System.Windows.Automation.ScrollAmount]::NoAmount);Start-Sleep -Milliseconds 350}
    for($i=0;$i -lt 12;$i++){$sp.Scroll([System.Windows.Automation.ScrollAmount]::LargeDecrement,[System.Windows.Automation.ScrollAmount]::NoAmount);Start-Sleep -Milliseconds 250}
  }catch{Write-Host "scroll: $_"}
}
Start-Sleep -Seconds 6
$imgs=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Image)),(New-Object System.Windows.Automation.PropertyCondition($AE::IsOffscreenProperty,$false)))))
Write-Host "visible images: $($imgs.Count)"
$cl="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test\crash.log"
if(Test-Path $cl){Write-Host "crash.log: $((Get-Item $cl).Length) bytes"}else{Write-Host "no crash.log"}
Write-Host "alive: $(-not $p.HasExited)"
