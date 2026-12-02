Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$mw=($AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc) | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$pg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"PageRecords")))
$r=$pg.Current.BoundingRectangle
Write-Host ("PageRecords: y={0:F0} h={1:F0} x={2:F0} w={3:F0} type={4}" -f $r.Y,$r.Height,$r.X,$r.Width,$pg.Current.ControlType.ProgrammaticName)
try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
  Write-Host ("v%={0:F1} view={1:F1} canV={2} canH={3}" -f $sp.Current.VerticalScrollPercent,$sp.Current.VerticalViewSize,$sp.Current.VerticallyScrollable,$sp.Current.HorizontallyScrollable)
  $sp.SetScrollPercent(-1,0); Start-Sleep -Milliseconds 500
  $r2=$pg.Current.BoundingRectangle
}catch{Write-Host "no scrollpattern"}
$ts=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"TxtSearch")))
$r3=$ts.Current.BoundingRectangle
Write-Host ("TxtSearch now y={0:F0}" -f $r3.Y)
