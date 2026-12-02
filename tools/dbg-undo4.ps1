Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M7{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$del=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"BtnDeleteRec")))
$r=$del.Current.BoundingRectangle
$x=[int]($r.X+$r.Width/2);$y=[int]($r.Y+$r.Height/2)
[M7]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null;Start-Sleep -Milliseconds 500
[M7]::SetCursorPos($x,$y)|Out-Null;Start-Sleep -Milliseconds 200
[M7]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 80;[M7]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
for($i=0;$i -lt 10;$i++){
  Start-Sleep -Milliseconds 400
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
  foreach($w in $wins){ Write-Host ("t={0} win '{1}'" -f ($i*400),$w.Current.Name) }
}
