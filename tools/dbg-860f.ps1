param([int]$W=876,[int]$H=670,[int]$X=100,[int]$Y=50)
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M9{
 [DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
[M9]::MoveWindow([IntPtr]$p.MainWindowHandle,$X,$Y,$W,$H,$true)|Out-Null
Start-Sleep -Milliseconds 800
function Get-Mw{ $wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id); return ($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1) }
$mw=Get-Mw
# activate via title bar click
$wr=$mw.Current.BoundingRectangle
[M9]::SetCursorPos([int]($wr.X+$wr.Width/2),[int]($wr.Y+10))|Out-Null
[M9]::mouse_event(2,0,0,0,[UIntPtr]::Zero);[M9]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
Start-Sleep -Milliseconds 400
function Click-El($el){$r=$el.Current.BoundingRectangle;[M9]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))|Out-Null;Start-Sleep -Milliseconds 120;[M9]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M9]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
function Find($root,$id){return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))}
$nav=Find $mw "NavRecords"; if($nav){Click-El $nav}
Start-Sleep -Seconds 3
$mw=Get-Mw
# scroll page to top
$pg=Find $mw "PageRecords"
if($pg){try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern);$sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll,0)}catch{}}
Start-Sleep -Milliseconds 800
$wr=$mw.Current.BoundingRectangle
Write-Host ("window {0:F0}x{1:F0}" -f $wr.Width,$wr.Height)
foreach($id in @("TxtSearch","TxtRecordCount","LstRecords","BtnReprint","BtnReissue","BtnEditRec","BtnExportRec","BtnDeleteRec","BtnOpenPreview","BtnShowFile","BtnEditPhotoCard","LstHistory")){
  $el=Find $mw $id
  if($el){$r=$el.Current.BoundingRectangle
    $vis = ($r.Y -ge $wr.Y-1) -and (($r.Y+$r.Height) -le ($wr.Y+$wr.Height+1))
    Write-Host ("{0}: y={1:F0} h={2:F0} fullyVisible={3}" -f $id,$r.Y,$r.Height,$vis)
  } else {Write-Host "$id none"}
}
$cl="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test\crash.log"
if(Test-Path $cl){Write-Host "crash.log: $((Get-Item $cl).Length)"}else{Write-Host "no crash.log"}
