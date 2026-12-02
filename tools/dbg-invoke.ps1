param([string]$DataDir = "C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-f8f12c77")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$proc=Start-Process $exe -PassThru
Start-Sleep -Seconds 4
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
$all=$ae.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
foreach($el in $all){
  $aid=$el.Current.AutomationId
  if($aid -match 'Nav|Btn|LstRecords|TxtSearch|Cmb|DataTools|Menu'){ 
    $pats=@()
    try{ if($el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)){$pats+='Invoke'} }catch{}
    try{ if($el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)){$pats+='SelItem'} }catch{}
    try{ if($el.GetCurrentPattern([System.Windows.Automation.LegacyIAccessiblePattern]::Pattern)){$pats+='Legacy'} }catch{}
    Write-Host ("{0} '{1}' aid={2} -> {3}" -f $el.Current.ControlType.ProgrammaticName,$el.Current.Name,$aid,($pats -join ','))
  }
}
Stop-Process -Id $proc.Id -Force
