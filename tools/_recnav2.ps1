Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
$lst=El 'LstRecords'
if(-not $lst){'no LstRecords';exit}
$rows=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
'rows: '+$rows.Count
if($rows.Count -gt 0){
  try{$rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{'sel: '+$_.Exception.Message}
  Start-Sleep -Milliseconds 900
  $edit=El 'BtnEditRec'
  if($edit){ try{$edit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'invoked edit'}catch{'edit: '+$_.Exception.Message} } else {'no BtnEditRec'}
  Start-Sleep -Milliseconds 1000
}
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows: '+$wins.Count
foreach($w in $wins){ '  '+$w.Current.Name }
