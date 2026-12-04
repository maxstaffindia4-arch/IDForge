param([string]$Exe='F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe',
      [string]$TempDir='C:\Users\Max\AppData\Local\Temp\idforge-about',
      [int]$Width=860,[int]$Height=620)
$env:IDFORGE_DATA_DIR=$TempDir
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;using System.Runtime.InteropServices;
public class W2{[DllImport("user32.dll")]public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int cx,int cy,uint f);[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out RECT r);[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);public struct RECT{public int Left,Top,Right,Bottom;}}
"@
$p=Start-Process -FilePath $Exe -PassThru; Start-Sleep 5
$root=[System.Windows.Automation.AutomationElement]::RootElement
$main=$null; for($i=0;$i -lt 10 -and -not $main;$i++){Start-Sleep -Milliseconds 500;$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))}
[W2]::SetWindowPos($main.Current.NativeWindowHandle,[IntPtr]::Zero,60,30,$Width+16,$Height+39,[uint32]0x0040)|Out-Null
Start-Sleep -Milliseconds 800
# find About nav button via UIA and invoke
$about=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty,'About IDForge')))
if($about){$about.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}else{'NO ABOUT BTN'}
Start-Sleep -Milliseconds 900
$dlg=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))
# dialog is second top-level window of same process — find window titled IDForge
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))
$dlg=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge' -and $w.Current.NativeWindowHandle -ne $main.Current.NativeWindowHandle){$dlg=$w} }
if(-not $dlg){'NO DIALOG';$p.Kill();exit 1}
$r=New-Object W2+RECT;[W2]::GetWindowRect($dlg.Current.NativeWindowHandle,[ref]$r)|Out-Null
'about dlg: pos=('+$r.Left+','+$r.Top+') size='+($r.Right-$r.Left)+'x'+($r.Bottom-$r.Top)
$all=$dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
foreach($e in $all){ if($e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button){'  BTN: '+$e.Current.Name} }
# screenshot
[W2]::SetForegroundWindow($dlg.Current.NativeWindowHandle)|Out-Null;Start-Sleep -Milliseconds 400
$bmp=New-Object System.Drawing.Bitmap($r.Right-$r.Left,$r.Bottom-$r.Top);$g=[System.Drawing.Graphics]::FromImage($bmp);$hdc=$g.GetHdc();[W2]::PrintWindow($dlg.Current.NativeWindowHandle,$hdc,2)|Out-Null;$g.ReleaseHdc($hdc);$g.Dispose()
New-Item -ItemType Directory -Force 'F:\Web Design\ID Card Tool\docs\redesign\shots'|Out-Null
$bmp.Save('F:\Web Design\ID Card Tool\docs\redesign\shots\dialog-about-860x620.png');$bmp.Dispose()
$p.Kill()
