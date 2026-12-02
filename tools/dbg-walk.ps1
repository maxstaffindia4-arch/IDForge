Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$tw=[System.Windows.Automation.TreeWalker]::ControlViewWalker
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"LstRecords")))
$cur=$dg
for($i=0;$i -lt 8 -and $cur;$i++){
  $r=$cur.Current.BoundingRectangle
  Write-Host ("{0} '{1}' y={2:F0} h={3:F0} x={4:F0} w={5:F0}" -f $cur.Current.ControlType.ProgrammaticName,$cur.Current.Name,$r.Y,$r.Height,$r.X,$r.Width)
  $cur=$tw.GetParent($cur)
}
