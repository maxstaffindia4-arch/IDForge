param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
function FindDialog{
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Window)),(New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,"Unfinished batch")))))
  if($wins.Count -gt 0){return $wins[0]}
  return $null
}
function ClickBtn($dlg,$name){
  $b=$dlg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,$name)),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))))
  if(-not $b){return $false}
  try{$ip=$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern);$ip.Invoke();return $true}catch{return $false}
}
$p1=Start-Process $exe -PassThru
$d=$null; for($i=0;$i -lt 30;$i++){Start-Sleep -Milliseconds 500;$d=FindDialog;if($d){break}}
Write-Host "prompt found: $([bool]$d)"
if($d){
  Start-Sleep -Milliseconds 300
  $ok=ClickBtn $d "Cancel"
  Write-Host "Cancel clicked: $ok"
  Start-Sleep -Seconds 1
  # verify dialog closed
  $d3=FindDialog; Write-Host "dialog still open: $([bool]$d3)"
}
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
# relaunch, watch 20s for prompt
$p2=Start-Process $exe -PassThru
$d2=$null; for($i=0;$i -lt 40;$i++){Start-Sleep -Milliseconds 500;$d2=FindDialog;if($d2){break}}
Write-Host "after relaunch, prompt found: $([bool]$d2)"
Write-Host "session status in db check deferred to python"
