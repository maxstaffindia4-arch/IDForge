Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$del=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"BtnDeleteRec")))
Write-Host "enabled=$($del.Current.IsEnabled)"
try{$del.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();Write-Host "invoked"}catch{Write-Host "invoke fail: $_"}
for($i=0;$i -lt 8;$i++){
  Start-Sleep -Milliseconds 500
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
  foreach($w in $wins){ Write-Host "win '$($w.Current.Name)'" }
}
