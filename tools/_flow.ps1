param([string]$Btn='BtnReissue')
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
$main=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge'){ $main=$w; break } }
if(-not $main){'no main';exit}
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
# ensure on Records
$title=$proc.MainWindowTitle
if($title -notmatch 'Records'){
  $nav=El 'NavRecords'
  if($nav){ try{$nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{} }
  Start-Sleep -Milliseconds 3000
}
$proc.Refresh()
'records? '+($proc.MainWindowTitle -match 'Records')
$lst=El 'LstRecords'
if(-not $lst){'no LstRecords';exit}
$rows=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
'rows='+$rows.Count
if($rows.Count -gt 0){
  try{$rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()}catch{}
  Start-Sleep -Milliseconds 900
  $b=El $Btn
  if($b){ 'btn '+$Btn+' enabled='+$b.Current.IsEnabled; try{$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();'invoked '+$Btn}catch{'inv fail'} } else {'no '+$Btn}
}
Start-Sleep -Milliseconds 1800
$wins2=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows='+$wins2.Count
foreach($w in $wins2){ '  '+$w.Current.Name }
