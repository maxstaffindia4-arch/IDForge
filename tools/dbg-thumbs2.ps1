Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
foreach($w in $wins){Write-Host "win: '$($w.Current.Name)'"}
$mw=$wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1
# find DataGrid and count rows/images
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
if($dg){
  $rows=$dg.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataItem)))
  Write-Host "grid rows: $($rows.Count)"
}
$imgs=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Image)),(New-Object System.Windows.Automation.PropertyCondition($AE::IsOffscreenProperty,$false)))))
Write-Host "visible images: $($imgs.Count)"
# any text showing page name
$txts=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Text)))
$names=@(); foreach($t in $txts){$names+=$t.Current.Name}
Write-Host ($names | Select-Object -First 25) -join ' | '
