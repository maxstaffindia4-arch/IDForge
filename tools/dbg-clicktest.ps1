$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct PT8{public int X,Y;}
public struct R8{public int L,T,R,B;}
public static class W8{
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr i,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint dx,uint dy,int d,IntPtr e);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out PT8 p);
}
'@
$env:IDFORGE_DATA_DIR="C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-37293920"
$proc=Start-Process "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe" -PassThru
Start-Sleep -Seconds 5
[W8]::ShowWindow($proc.MainWindowHandle,9)|Out-Null
[W8]::SetWindowPos($proc.MainWindowHandle,[IntPtr]::Zero,40,20,1280,800,0x40)|Out-Null
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
# click on the big "New card" heading area / empty space center of window to test any click
# use nav NewCard radio (already selected page) - instead click window center background
[W8]::SetCursorPos(640,400)|Out-Null
Start-Sleep -Milliseconds 200
$cp=New-Object PT8;[W8]::GetCursorPos([ref]$cp)|Out-Null
Write-Host "cursor before click: $($cp.X),$($cp.Y)"
[W8]::mouse_event(2,0,0,0,[IntPtr]::Zero);Start-Sleep -Milliseconds 80;[W8]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 1
# now click nav records for real
$nav=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavRecords')))
$nr=$nav.Current.BoundingRectangle
[W8]::SetCursorPos([int]($nr.X+$nr.Width/2),[int]($nr.Y+$nr.Height/2))|Out-Null
[W8]::mouse_event(2,0,0,0,[IntPtr]::Zero);Start-Sleep -Milliseconds 80;[W8]::mouse_event(4,0,0,0,[IntPtr]::Zero)
Start-Sleep -Seconds 2
Write-Host "title: $($proc.MainWindowTitle)"
$fe=[System.Windows.Automation.AutomationElement]::FocusedElement
Write-Host "focused: $($fe.Current.ControlType.ProgrammaticName) '$($fe.Current.Name)' aid=$($fe.Current.AutomationId)"
Stop-Process -Id $proc.Id -Force
