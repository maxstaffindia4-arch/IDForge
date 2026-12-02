param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
Start-Sleep -Seconds 6
$wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
foreach($w in $wins){ Write-Host ("topwin '{0}' class={1}" -f $w.Current.Name,$w.Current.ClassName) }
# also all windows of the app pid
$wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
$aw=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
foreach($w in $aw){ Write-Host ("appwin '{0}'" -f $w.Current.Name) }
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
