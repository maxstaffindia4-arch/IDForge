Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$pg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"PageRecords")))
# all descendants of PageRecords sorted by Y
$all=$pg.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
$items=@()
foreach($e in $all){$r=$e.Current.BoundingRectangle;if($r.Y -gt 0 -and $r.Height -gt 0 -and $r.Y -lt 720){$items+=[pscustomobject]@{Y=[int]$r.Y;H=[int]$r.Height;N=$e.Current.Name;T=$e.Current.ControlType.ProgrammaticName.Replace('ControlType.','')}}}
$items | Sort-Object Y | Select-Object -First 30 | ForEach-Object { Write-Host ("y={0} h={1} {2} '{3}'" -f $_.Y,$_.H,$_.T,$_.N.Substring(0,[Math]::Min(40,$_.N.Length))) }
