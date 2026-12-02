Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$wr=$mw.Current.BoundingRectangle
Write-Host ("window {0:F0},{1:F0} {2:F0}x{3:F0}" -f $wr.X,$wr.Y,$wr.Width,$wr.Height)
foreach($id in @("NavRecords","PageRecords","PnlRecDetail","TxtRecordCount","NavNewCard")){
  $el=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){$r=$el.Current.BoundingRectangle;Write-Host ("{0}: {1:F0},{2:F0} {3:F0}x{4:F0} off={5}" -f $id,$r.X,$r.Y,$r.Width,$r.Height,$el.Current.IsOffscreen)}else{Write-Host "${id}: none"}
}
