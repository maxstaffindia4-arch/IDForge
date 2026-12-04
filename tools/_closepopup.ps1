Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
foreach($w in $wins){
  if($w.Current.Name -match 'New card' -and $w.Current.Name -notmatch 'IDForge - Records'){
    $cancel=$w.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty,'Cancel')))
    if($cancel){ try{$cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'cancelled popup'}catch{'cancel fail'} }
    else { 'no cancel btn in popup' }
  }
}
