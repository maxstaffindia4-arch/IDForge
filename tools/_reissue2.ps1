Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Where-Object {$_.MainWindowTitle -match 'IDForge'} | Select-Object -First 1
if(-not $proc){'no proc';exit}
Start-Sleep -Milliseconds 500
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
$main=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge'){ $main=$w; break } }
if(-not $main){'no main';exit}
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
$nav=El 'NavRecords'
if($nav){ try{$nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{'navsel: '+$_.Exception.Message} }
Start-Sleep -Milliseconds 2000
$lst=El 'LstRecords'
if(-not $lst){'no LstRecords after nav';exit}
$rows=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
'rows='+$rows.Count
if($rows.Count -gt 0){
  try{$rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{}
  Start-Sleep -Milliseconds 800
  $b=El 'BtnReissue'
  if($b){ 'reissue enabled='+$b.Current.IsEnabled; try{$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'invoked'}catch{'inv: '+$_.Exception.Message} } else {'no BtnReissue'}
}
Start-Sleep -Milliseconds 1500
$wins2=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows: '+$wins2.Count
foreach($w in $wins2){ '  '+$w.Current.Name }
