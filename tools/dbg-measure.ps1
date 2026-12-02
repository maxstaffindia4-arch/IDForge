$ErrorActionPreference='Continue'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement];$CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$root=$AE::FromHandle($p.MainWindowHandle)
$pg=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,'PageRecords')))
$pr=$pg.Current.BoundingRectangle
Write-Host ("PageRecords y={0:F0} h={1:F0} bottom={2:F0}" -f $pr.Y,$pr.Height,($pr.Y+$pr.Height))
$sp=$null
try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)}catch{}
if($sp){Write-Host ("canV={0} v%={1:F1} view={2:F1}" -f $sp.Current.VerticallyScrollable,$sp.Current.VerticalScrollPercent,$sp.Current.VerticalViewSize)
  if($sp.Current.VerticallyScrollable){$sp.SetScrollPercent(-1,0);Start-Sleep -Milliseconds 500}}else{Write-Host "no ScrollPattern"}
foreach($id in @('TxtSearch','LstRecords','BtnReprint','BtnReissue','BtnEditRec','BtnExportRec','BtnDeleteRec','LstHistory','TxtHistoryEmpty','PnlRecDetail','BtnEditPhotoCard','BtnOpenPreview','BtnShowCardFile')){
  $el=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){
    $er=$el.Current.BoundingRectangle
    Write-Host ("{0,-16} y={1,5:F0} h={2,4:F0} bottom={3,5:F0} x={4,5:F0} w={5,4:F0}" -f $id,$er.Y,$er.Height,($er.Y+$er.Height),$er.X,$er.Width)
  }else{Write-Host "$id : NOT FOUND"}
}
$wr=$root.Current.BoundingRectangle
Write-Host ("Window bottom={0:F0}" -f ($wr.Y+$wr.Height))
