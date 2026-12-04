Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
$nav=El 'NavRecords'
if($nav){ try{$nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{ try{$nav.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}catch{'nav fail: '+$_.Exception.Message} } } else {'no nav'}
Start-Sleep -Milliseconds 1500
$lst=El 'LstRecords'
if(-not $lst){'no LstRecords';exit}
$items=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem)))
'items: '+$items.Count
if($items.Count -gt 0){
  try{$items[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{'sel fail'}
  Start-Sleep -Milliseconds 800
  $edit=El 'BtnEditRec'
  if($edit){ try{$edit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'invoked edit'}catch{'edit invoke fail'} } else {'no BtnEditRec'}
  Start-Sleep -Milliseconds 1000
}
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows: '+$wins.Count
foreach($w in $wins){ '  '+$w.Current.Name }
