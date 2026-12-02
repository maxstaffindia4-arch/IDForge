Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$all=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,$wc)
$btns=$all | Where-Object {$_.Current.ControlType -eq $CT::Button}
foreach($b in $btns){ if($b.Current.Name -match 'Delete|Cancel|Undo|Move'){ Write-Host "btn '$($b.Current.Name)'" } }
# click the Delete confirm (destructive) — find button whose name is exactly 'Delete'
foreach($b in $btns){ if($b.Current.Name -eq 'Delete'){ try{$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke();Write-Host "confirmed"}catch{Write-Host "fail $_"}; break } }
Start-Sleep -Seconds 2
# check undo banner + button width
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$undoBtn=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button))) | Where-Object {$_.Current.Name -eq 'Undo'}
foreach($b in $undoBtn){$r=$b.Current.BoundingRectangle;Write-Host ("Undo btn: w={0:F0} h={1:F0} x={2:F0}" -f $r.Width,$r.Height,$r.X)}
$cnt=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"TxtRecordCount")))
Write-Host "count: $($cnt.Current.Name)"
