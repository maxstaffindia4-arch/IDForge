Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords")))
Write-Host "nav type=$($nav.Current.ControlType.ProgrammaticName) name='$($nav.Current.Name)'"
# try all patterns
foreach($pat in @([System.Windows.Automation.InvokePattern]::Pattern,[System.Windows.Automation.SelectionItemPattern]::Pattern,[System.Windows.Automation.TogglePattern]::Pattern)){
  try{$nav.GetCurrentPattern($pat);Write-Host "has $($pat.ProgrammaticName)"}catch{Write-Host "no $($pat.ProgrammaticName)"}
}
try{$nav.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();Write-Host "invoked"}catch{Write-Host "invoke fail"}
Start-Sleep -Seconds 2
$has=($mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"LstRecords"))) -ne $null)
Write-Host "records grid: $has"
