Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge | Select-Object -First 1
'proc='+$proc.Id+' title='+$proc.MainWindowTitle
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'windows='+$wins.Count
foreach($w in $wins){ '  '+$w.Current.Name+' cls='+$w.Current.ClassName }
$main=$wins | Where-Object {$_.Current.Name -match 'IDForge'} | Select-Object -First 1
if($main){
  $all=$main.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
  'descendants='+$all.Count
  $n=0; foreach($e in $all){ if($e.Current.AutomationId -match 'Page|Nav|Lst' -and $n -lt 15){ $e.Current.AutomationId; $n++ } }
}
