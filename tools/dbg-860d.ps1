Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$p=Get-Process IDForge | Select-Object -First 1
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
$mw=($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
$pg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"PageRecords")))
try{$sp=$pg.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
  Write-Host ("vpercent={0} hpercent={1} viewheight={2:F0} extheight={3:F0}" -f $sp.Current.VerticalScrollPercent,$sp.Current.HorizontalScrollPercent,$sp.Current.VerticallyScrollable,$sp.Current.VerticalViewSize)
  $sp.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll,0)
}catch{Write-Host "scroll fail: $_"}
Start-Sleep -Milliseconds 800
foreach($id in @("TxtSearch","TxtRecordCount","BtnReprint","BtnDeleteRec","BtnOpenPreview")){
  $el=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id)))
  if($el){$r=$el.Current.BoundingRectangle;Write-Host ("{0}: {1:F0},{2:F0} {3:F0}x{4:F0}" -f $id,$r.X,$r.Y,$r.Width,$r.Height)}
}
