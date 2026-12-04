Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
foreach($id in 'PageNewCard','PageBatch','PageRecords','PageSettings','PnlRecordsBody','GridRecordsBody','TxtSearch','DgBatch','LstRecords'){
  $el=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id)))
  "$id : "+$(if($el){'FOUND offscreen='+$el.Current.IsOffscreen}else{'absent'})
}
