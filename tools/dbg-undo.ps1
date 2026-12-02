Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M4{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
function Click-El($el){
  $r=$el.Current.BoundingRectangle
  [M4]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null; Start-Sleep -Milliseconds 300
  [M4]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))|Out-Null; Start-Sleep -Milliseconds 120
  [M4]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M4]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$del=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"BtnDeleteRec")))
Write-Host "del enabled: $($del.Current.IsEnabled)"
if($del.Current.IsEnabled){Click-El $del}
Start-Sleep -Seconds 2
# dump all top-level windows
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
foreach($w in $wins){ if($w.Current.ProcessId -eq $p.Id){Write-Host "win: '$($w.Current.Name)'"} }
