$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class U32 {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr i, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, IntPtr e);
}
public struct RECT { public int Left,Top,Right,Bottom; }
'@
$dataDir = 'C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-e2bff7bf'
$psi = New-Object System.Diagnostics.ProcessStartInfo 'F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe'
$psi.UseShellExecute = $false
$psi.EnvironmentVariables['IDFORGE_DATA_DIR'] = $dataDir
$p = [System.Diagnostics.Process]::Start($psi)
for ($i=0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -m 500; $p.Refresh() }
Start-Sleep -Seconds 2
[U32]::SetWindowPos($p.MainWindowHandle,[IntPtr]::Zero,60,40,1280,800,0x0040) | Out-Null
Start-Sleep -Seconds 1
$rc = New-Object RECT
[U32]::GetWindowRect($p.MainWindowHandle,[ref]$rc) | Out-Null
Write-Output ("window rect: {0},{1} - {2},{3}  {4}x{5}" -f $rc.Left,$rc.Top,$rc.Right,$rc.Bottom,($rc.Right-$rc.Left),($rc.Bottom-$rc.Top))
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$root=$AE::FromHandle($p.MainWindowHandle)
function Find-ByAid($root,$aid,$type){
  $cond=New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$aid)),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$type)))
  return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
}
$nav=Find-ByAid $root 'NavRecords' $CT::RadioButton
$r=$nav.Current.BoundingRectangle
[U32]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
[U32]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2)); Start-Sleep -m 150; [U32]::mouse_event(2,0,0,0,0); Start-Sleep -m 60; [U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Seconds 2
$dg=Find-ByAid $root 'LstRecords' $CT::DataGrid
$gr=$dg.Current.BoundingRectangle
Write-Output ("grid rect: " + $gr)
[U32]::SetCursorPos([int]($gr.X+200),[int]($gr.Y+45)); Start-Sleep -m 200; [U32]::mouse_event(2,0,0,0,0); Start-Sleep -m 60; [U32]::mouse_event(4,0,0,0,0)
Start-Sleep -Seconds 2
foreach ($aid in 'BtnDeleteRec','BtnReprint','BtnReissue','TxtStatusCount','PnlRecDetail') {
  foreach ($t in @($CT::Button,$CT::Text,$CT::Custom,$CT::Pane,$CT::Group)) {
    $b=Find-ByAid $root $aid $t
    if ($b) { Write-Output ($aid + ' [' + $t.ProgrammaticName + '] rect=' + $b.Current.BoundingRectangle + ' enabled=' + $b.Current.IsEnabled + ' offscreen=' + $b.Current.IsOffscreen); break }
  }
}
$p | Stop-Process -Force
