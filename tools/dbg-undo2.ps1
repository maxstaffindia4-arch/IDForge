Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M5{
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
[M5]::ShowWindow([IntPtr]$p.MainWindowHandle,9)|Out-Null
[M5]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 600
[System.Windows.Forms.SendKeys]::SendWait("{DELETE}")
Start-Sleep -Seconds 2
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
foreach($w in $wins){ if($w.Current.ProcessId -eq $p.Id){Write-Host "win: '$($w.Current.Name)'"} }
