Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M{[DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,IntPtr e);[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);}
"@
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
$main=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge'){ $main=$w; break } }
$nav=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')))
$r=$nav.Current.BoundingRectangle
[M]::SetForegroundWindow([IntPtr]$main.Current.NativeWindowHandle)|Out-Null
Start-Sleep -Milliseconds 400
[M]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))|Out-Null
Start-Sleep -Milliseconds 200
[M]::mouse_event(0x0002,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60; [M]::mouse_event(0x0004,0,0,0,[IntPtr]::Zero)
Start-Sleep -Milliseconds 2000
'clicked nav at '+$r.X+','+$r.Y
