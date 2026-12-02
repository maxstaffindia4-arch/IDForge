param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
for($i=0;$i -lt 40;$i++){
  Start-Sleep -Milliseconds 500
  $wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
  foreach($w in $wins){
    Write-Host ("appwin name='{0}' class={1} type={2}" -f $w.Current.Name,$w.Current.ClassName,$w.Current.ControlType.ProgrammaticName)
  }
  # dump all root children too
  $all=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
  foreach($w in $all){
    if($w.Current.Name -match 'batch|Batch|Unfinished|resume|Resume'){
      Write-Host ("HIT name='{0}' class={1}" -f $w.Current.Name,$w.Current.ClassName)
    }
  }
}
