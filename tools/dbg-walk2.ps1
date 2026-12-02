Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]
$tw=[System.Windows.Automation.TreeWalker]::ControlViewWalker
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window} | Select-Object -First 1)
# find element with text 'Records' title font 20 — use TxtSearch instead
$ts=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"TxtSearch")))
$cur=$ts
for($i=0;$i -lt 10 -and $cur;$i++){
  $r=$cur.Current.BoundingRectangle
  Write-Host ("{0} '{1}' y={2:F0} h={3:F0} x={4:F0} w={5:F0}" -f $cur.Current.ControlType.ProgrammaticName,$cur.Current.Name,$r.Y,$r.Height,$r.X,$r.Width)
  $cur=$tw.GetParent($cur)
}
