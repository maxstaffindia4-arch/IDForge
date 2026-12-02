param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
function FindWin($name){
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Window)))
  foreach($w in $wins){ if($w.Current.Name -eq $name){return $w} }
  return $null
}
function ClickBtn($dlg,$name){
  $b=$dlg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty,$name)),(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))))
  if($b){ try{$ip=$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern);$ip.Invoke();return $true}catch{} }
  return $false
}
$env:IDFORGE_DATA_DIR=$DataDir
# launch 1: prompt should appear
$p1=Start-Process $exe -PassThru
$d=FindWin "Unfinished batch"; $tries=0
# poll manually
for($i=0;$i -lt 25 -and -not $d;$i++){Start-Sleep -Milliseconds 500;$d=FindWin "Unfinished batch"}
Write-Host "launch1 prompt found: $([bool]$d)"
if($d){
  $ok=ClickBtn $d "Cancel"
  Write-Host "clicked Cancel: $ok"
  Start-Sleep -Milliseconds 800
}
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
# launch 2: prompt must NOT appear
$p2=Start-Process $exe -PassThru
$d2=$null
for($i=0;$i -lt 20;$i++){Start-Sleep -Milliseconds 500;$d2=FindWin "Unfinished batch";if($d2){break}}
Write-Host "launch2 prompt found: $([bool]$d2)  title=$($p2.MainWindowTitle)"
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
