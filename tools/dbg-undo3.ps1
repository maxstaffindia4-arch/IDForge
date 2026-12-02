Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M6{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
function ClickAt($x,$y){[M6]::SetCursorPos($x,$y)|Out-Null;Start-Sleep -Milliseconds 120;[M6]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M6]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$wr=$mw.Current.BoundingRectangle
# click title bar center to activate
ClickAt ([int]($wr.X+$wr.Width/2)) ([int]($wr.Y+10))
Start-Sleep -Milliseconds 600
$fg=[M6]::GetForegroundWindow(); $fpid=0;[M6]::GetWindowThreadProcessId($fg,[ref]$fpid)|Out-Null
Write-Host "foreground pid: $fpid (app: $($p.Id))"
# find delete button, ensure visible
$del=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"BtnDeleteRec")))
try{$del.SetFocus()}catch{}
Start-Sleep -Milliseconds 300
$r=$del.Current.BoundingRectangle
Write-Host ("del rect {0:F0},{1:F0} {2:F0}x{3:F0} enabled={4}" -f $r.X,$r.Y,$r.Width,$r.Height,$del.Current.IsEnabled)
ClickAt ([int]($r.X+$r.Width/2)) ([int]($r.Y+$r.Height/2))
Start-Sleep -Seconds 2
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
foreach($w in $wins){ if($w.Current.ProcessId -eq $p.Id){Write-Host "win: '$($w.Current.Name)'"} }
