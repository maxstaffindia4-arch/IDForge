Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M8{
 [DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
[M8]::MoveWindow([IntPtr]$p.MainWindowHandle,100,50,876,670,$true)|Out-Null
[M8]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null
Start-Sleep -Seconds 3
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$wr=$mw.Current.BoundingRectangle
Write-Host ("window {0:F0}x{1:F0} at {2:F0},{3:F0}" -f $wr.Width,$wr.Height,$wr.X,$wr.Y)
foreach($id in @("BtnReprint","BtnReissue","BtnEditRec","BtnExportRec","BtnDeleteRec","BtnOpenPreview","BtnShowFile","BtnEditPhotoCard","TxtSearch","CmbIssuedFilter")){
  $el=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){$r=$el.Current.BoundingRectangle
    $inside = ($r.X -ge $wr.X) -and ($r.Y -ge $wr.Y) -and (($r.X+$r.Width) -le ($wr.X+$wr.Width+2)) -and (($r.Y+$r.Height) -le ($wr.Y+$wr.Height+2))
    Write-Host ("{0}: {1:F0},{2:F0} {3:F0}x{4:F0} inside={5}" -f $id,$r.X,$r.Y,$r.Width,$r.Height,$inside)
  } else {Write-Host "$id : not found"}
}
$cl="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test\crash.log"
if(Test-Path $cl){Write-Host "crash.log: $((Get-Item $cl).Length)"}else{Write-Host "no crash.log"}
