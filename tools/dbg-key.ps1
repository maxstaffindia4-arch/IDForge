param()
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;using System.Text;
public static class KK {
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
}
'@
# what is 133474?
foreach($h in @(133474,133448)){
  $cn=New-Object System.Text.StringBuilder 256; $wt=New-Object System.Text.StringBuilder 256
  [KK]::GetClassName([IntPtr]$h,$cn,256)|Out-Null; [KK]::GetWindowText([IntPtr]$h,$wt,256)|Out-Null
  Write-Host ("hwnd={0} class={1} text={2} vis={3}" -f $h,$cn,$wt,[KK]::IsWindowVisible([IntPtr]$h))
}
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-f8f12c77"
$proc=Start-Process $exe -PassThru
Start-Sleep -Seconds 4
$hwnd=$proc.MainWindowHandle
# post F1 (0x70) -> should open Help window (TryHandleAppKey, no modifiers)
[KK]::PostMessage($hwnd,0x100,[IntPtr]0x70,[IntPtr]0x003C0001)|Out-Null
[KK]::PostMessage($hwnd,0x101,[IntPtr]0x70,[IntPtr]0xC03C0001)|Out-Null
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$all=$ae.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
$help=$false
foreach($el in $all){ if($el.Current.Name -match 'Help|Shortcut'){ $help=$true; break } }
$wins=$ae.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
Write-Host "children of main: $($wins.Count)"
# check top-level windows of process for a Help window
$root=[System.Windows.Automation.AutomationElement]::RootElement
$wc=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)
$tops=$root.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
foreach($t in $tops){ Write-Host ("topwin '{0}'" -f $t.Current.Name) }
Stop-Process -Id $proc.Id -Force
