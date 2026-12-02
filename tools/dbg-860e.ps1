Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
function Get-R($id){$el=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)));if($el){$r=$el.Current.BoundingRectangle;Write-Host ("{0}: y={1:F0} h={2:F0} x={3:F0} w={4:F0}" -f $id,$r.Y,$r.Height,$r.X,$r.Width)}else{Write-Host "$id none"}}
Get-R "PageRecords";Get-R "PnlRecordsBody";Get-R "LstRecords";Get-R "PnlRecDetail";Get-R "ImgRecPreview";Get-R "DtlDetails";Get-R "LstHistory";Get-R "TxtHistoryEmpty"
