Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Where-Object {$_.MainWindowTitle -match 'IDForge'} | Select-Object -First 1
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
$main=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge' -and $w.Current.Name -notmatch 'Delete|Edit|Issue|Discard|Restore|backup|folder|card'){ $main=$w; break } }
if(-not $main){ foreach($w in $wins){ if($w.Current.Name -match 'IDForge'){ $main=$w } } }
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
$lst=El 'LstRecords'
if($lst){
  $rows=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
  if($rows.Count -gt 0){ try{$rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{} ; Start-Sleep -Milliseconds 700 }
}
$b=El 'BtnDeleteRec'
if($b){ 'enabled='+$b.Current.IsEnabled; try{$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'invoked'}catch{'inv: '+$_.Exception.Message} } else {'no BtnDeleteRec'}
Start-Sleep -Milliseconds 1200
$wins2=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows: '+$wins2.Count
foreach($w in $wins2){ '  '+$w.Current.Name }
