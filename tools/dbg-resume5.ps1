param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
function FindDialog{
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
  foreach($w in $wins){ if($w.Current.Name -eq "Unfinished batch"){return $w} }
  return $null
}
function ClickBtn($dlg,$name){
  $b=$dlg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,$name)),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))))
  if(-not $b){return $false}
  try{$ip=$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern);$ip.Invoke();return $true}catch{return $false}
}
# launch 1 — wait up to 40s for prompt
$p1=Start-Process $exe -PassThru
$d=$null; for($i=0;$i -lt 80;$i++){Start-Sleep -Milliseconds 500;$d=FindDialog;if($d){break}}
Write-Host "launch1 prompt found after ~$($i*500)ms: $([bool]$d)"
if($d){
  Start-Sleep -Milliseconds 500
  # list buttons for debug
  $btns=$d.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))
  foreach($b in $btns){Write-Host "  btn: '$($b.Current.Name)'"}
  $ok=ClickBtn $d "Cancel"
  Write-Host "Cancel clicked: $ok"
  Start-Sleep -Seconds 1
  Write-Host "dialog still open: $([bool](FindDialog))"
}
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
# launch 2 — watch 30s
$p2=Start-Process $exe -PassThru
$d2=$null; for($i=0;$i -lt 60;$i++){Start-Sleep -Milliseconds 500;$d2=FindDialog;if($d2){break}}
Write-Host "launch2 prompt found: $([bool]$d2)"
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
