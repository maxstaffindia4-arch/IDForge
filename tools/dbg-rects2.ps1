Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=$wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1
foreach($id in @("BtnOpenPreview","BtnShowFile","BtnEditPhotoCard","PnlRecPreview")){
  $el=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){$r=$el.Current.BoundingRectangle;Write-Host ("{0}: x={1:F0} y={2:F0} w={3:F0} h={4:F0}" -f $id,$r.X,$r.Y,$r.Width,$r.Height)}else{Write-Host "$id : not found"}
}
