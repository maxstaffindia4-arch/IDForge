Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Where-Object {$_.MainWindowTitle -match 'IDForge'} | Select-Object -First 1
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
$main=$null; foreach($w in $wins){ if($w.Current.Name -match 'IDForge'){ $main=$w; break } }
function El($id){ $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))) }
foreach($id in 'BtnEditRec','BtnDeleteRec','BtnReissue','BtnEditPhotoCard'){
  $b=El $id
  if($b){ "$id enabled="+$b.Current.IsEnabled+" offscreen="+$b.Current.IsOffscreen } else { "$id absent" }
}
$lst=El 'LstRecords'
$rows=$lst.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::DataItem)))
'rows='+$rows.Count
if($rows.Count -gt 0){ $sip=$rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern); 'row0 selected='+$sip.Current.IsSelected }
