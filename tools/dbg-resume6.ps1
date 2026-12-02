param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-resume-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
Start-Sleep -Seconds 8
$seen=@{}
for($i=0;$i -lt 24;$i++){
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
  foreach($w in $wins){
    $n=$w.Current.Name; $c=$w.Current.ClassName; $pid_=$w.Current.ProcessId
    if($pid_ -eq $p.Id -or $n -match 'batch|Batch|Unfinished|resume|Resume|crash|Crash'){
      $key="$n|$c"
      if(-not $seen.ContainsKey($key)){
        $seen[$key]=$true
        Write-Host ("WIN name='{0}' class={1} pid={2} type={3}" -f $n,$c,$pid_,$w.Current.ControlType.ProgrammaticName)
      }
    }
  }
  Start-Sleep -Milliseconds 500
}
Write-Host "done watching; leaving app running"
