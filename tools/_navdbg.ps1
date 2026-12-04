Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
foreach($id in 'NavNewCard','NavBatch','NavRecords','NavSettings'){
  $el=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id)))
  if($el){ $sp=$el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern); "$id selected="+$sp.Current.IsSelected }
}
$pr=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'PageRecords')))
'PageRecords: '+$(if($pr){$pr.Current.IsOffscreen}else{'absent'})
