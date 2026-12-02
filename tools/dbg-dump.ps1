Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"TxtSearch")))
$tw=[System.Windows.Automation.TreeWalker]::ControlViewWalker
$pane=$tw.GetParent($tw.GetParent($dg))
$all=$pane.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
$items=@()
foreach($e in $all){$r=$e.Current.BoundingRectangle;if($r.Height -gt 0 -and $r.Y -lt 460 -and $r.Y -gt 60){$nm=$e.Current.Name;if($nm.Length -gt 35){$nm=$nm.Substring(0,35)};$items+="{0,4} {1,4} {2,-12} {3}" -f [int]$r.Y,[int]$r.Height,$e.Current.ControlType.ProgrammaticName.Replace('ControlType.',''),$nm}}
$items | Sort-Object {[int]($_ -split ' ')[0]} | Select-Object -First 40
