$ErrorActionPreference='Continue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class U32{[DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);}
'@
$p=Get-Process IDForge | Select-Object -First 1
[U32]::SetForegroundWindow($p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 300
[U32]::MoveWindow($p.MainWindowHandle,60,40,1296,850,$true)|Out-Null
Start-Sleep -Milliseconds 1000
$AE=[System.Windows.Automation.AutomationElement]
$root=$AE::FromHandle($p.MainWindowHandle)
foreach($id in @('PageRecords','LstRecords','BtnReprint','BtnReissue','BtnEditRec','BtnExportRec','BtnDeleteRec','LstHistory','TxtHistoryEmpty')){
  $el=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){$er=$el.Current.BoundingRectangle;Write-Host ("{0,-16} y={1,5:F0} h={2,4:F0} bottom={3,5:F0} x={4,5:F0} w={5,4:F0}" -f $id,$er.Y,$er.Height,($er.Y+$er.Height),$er.X,$er.Width)}
  else{Write-Host "$id : NOT FOUND"}
}
$wr=$root.Current.BoundingRectangle
Write-Host ("Window bottom={0:F0}" -f ($wr.Y+$wr.Height))
$pg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'PageRecords')))
try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern);Write-Host ("canV={0} v%={1:F1}" -f $sp.Current.VerticallyScrollable,$sp.Current.VerticalScrollPercent)}catch{Write-Host "no ScrollPattern"}
