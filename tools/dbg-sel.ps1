Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]
$p=Get-Process IDForge | Select-Object -First 1
$root=$AE::FromHandle($p.MainWindowHandle)
foreach($id in @('BtnReprint','BtnReissue','BtnEditRec','BtnDeleteRec','TxtRecordInfo','TxtRecordsSubtitle')){
  $el=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){Write-Host ("{0,-18} enabled={1} name='{2}'" -f $id,$el.Current.IsEnabled,$el.Current.Name)}
}
