param([string]$Exe='F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe',
      [string]$TempDir='C:\Users\Max\AppData\Local\Temp\idforge-dlg',
      [int]$Width=860,[int]$Height=620)
$env:IDFORGE_DATA_DIR=$TempDir
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @"
using System;using System.Runtime.InteropServices;
public class W3{[DllImport("user32.dll")]public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int cx,int cy,uint f);[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out RECT r);[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);public struct RECT{public int Left,Top,Right,Bottom;}}
"@
$p=Start-Process -FilePath $Exe -PassThru; Start-Sleep 5
$root=[System.Windows.Automation.AutomationElement]::RootElement
$main=$null; for($i=0;$i -lt 10 -and -not $main;$i++){Start-Sleep -Milliseconds 500;$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))}
[W3]::SetWindowPos($main.Current.NativeWindowHandle,[IntPtr]::Zero,60,30,$Width+16,$Height+39,[uint32]0x0040)|Out-Null
Start-Sleep -Milliseconds 800
function Find-Dlg {
  $wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))
  foreach($w in $wins){ if($w.Current.NativeWindowHandle -ne $main.Current.NativeWindowHandle){return $w} }
  return $null
}
function Shot($dlg,$tag){
  $r=New-Object W3+RECT;[W3]::GetWindowRect($dlg.Current.NativeWindowHandle,[ref]$r)|Out-Null
  'dlg size='+($r.Right-$r.Left)+'x'+($r.Bottom-$r.Top)
  [W3]::SetForegroundWindow($dlg.Current.NativeWindowHandle)|Out-Null;Start-Sleep -Milliseconds 400
  $bmp=New-Object System.Drawing.Bitmap($r.Right-$r.Left,$r.Bottom-$r.Top);$g=[System.Drawing.Graphics]::FromImage($bmp);$hdc=$g.GetHdc();[W3]::PrintWindow($dlg.Current.NativeWindowHandle,$hdc,2)|Out-Null;$g.ReleaseHdc($hdc);$g.Dispose()
  $bmp.Save("F:\Web Design\ID Card Tool\docs\redesign\shots\dialog-$tag-860x620.png");$bmp.Dispose()
}
# About dialog
$about=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavAbout')))
if($about){$about.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}else{'NO NavAbout'}
Start-Sleep -Milliseconds 900
$dlg=Find-Dlg
if($dlg){
  'ABOUT: '+$dlg.Current.Name
  $all=$dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
  foreach($e in $all){ if($e.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button){'  BTN: '+$e.Current.Name} }
  Shot $dlg 'about'
  # Esc close
  $dlg.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)|Out-Null
}
# close via Close button if still open
$dlg2=Find-Dlg
if($dlg2){ $cb=$dlg2.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty,'Close'))); if($cb){$cb.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()} }
Start-Sleep -Milliseconds 500
$p.Kill()
