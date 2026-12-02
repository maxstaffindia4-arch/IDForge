param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
Start-Sleep -Seconds 6
# find main window
$mw=$null
for($i=0;$i -lt 20 -and -not $mw;$i++){
  $wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
  foreach($w in $wins){ if($w.Current.ControlType -eq $CT::Window){$mw=$w;break} }
  if(-not $mw){Start-Sleep -Milliseconds 500}
}
if(-not $mw){Write-Host "no main window"; exit 1}
Write-Host "main: $($mw.Current.Name)"
# activate + click NavRecords via invoke, fallback mouse click center
$nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords")),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::RadioButton)))))
if(-not $nav){ $nav=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"NavRecords"))) }
if($nav){
  try{$sp=$nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern);$sp.Select()}catch{}
  try{$ip=$nav.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern);$ip.Invoke()}catch{}
}
Start-Sleep -Seconds 3
# scroll the records grid down repeatedly to load thumbs for off-screen rows
$grid=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,"RecordsGrid")),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))))
if($grid){
  try{$sp=$grid.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    for($i=0;$i -lt 10;$i++){$sp.Scroll([System.Windows.Automation.ScrollAmount]::LargeIncrement,[System.Windows.Automation.ScrollAmount]::NoAmount);Start-Sleep -Milliseconds 400}
    for($i=0;$i -lt 10;$i++){$sp.Scroll([System.Windows.Automation.ScrollAmount]::LargeDecrement,[System.Windows.Automation.ScrollAmount]::NoAmount);Start-Sleep -Milliseconds 300}
  }catch{Write-Host "scroll fail: $_"}
}
Start-Sleep -Seconds 5
$alive = -not $p.HasExited
Write-Host "app alive: $alive"
$cl = Join-Path $DataDir "crash.log"
if(Test-Path $cl){ Write-Host "crash.log size: $((Get-Item $cl).Length)" } else { Write-Host "no crash.log" }
# count thumbnail images loaded
$imgs=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Image)))
Write-Host "images in tree: $($imgs.Count)"
