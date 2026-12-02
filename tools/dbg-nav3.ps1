Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class MB{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
function Get-Mw{ $wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id); return ($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1) }
$mw=Get-Mw
$nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords")))
$r=$nav.Current.BoundingRectangle;$x=[int]($r.X+$r.Width/2);$y=[int]($r.Y+$r.Height/2)
for($i=0;$i -lt 4;$i++){
  [MB]::SetCursorPos($x,$y)|Out-Null;Start-Sleep -Milliseconds 150
  [MB]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 80;[MB]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
  Start-Sleep -Seconds 1
  $mw=Get-Mw
  $has=($mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"LstRecords"))) -ne $null)
  $fg=[MB]::GetForegroundWindow();$fpid=0;[MB]::GetWindowThreadProcessId($fg,[ref]$fpid)|Out-Null
  Write-Host "try$i records=$has title='$($mw.Current.Name)' fg=$fpid"
  if($has){break}
}
