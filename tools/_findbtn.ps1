param([string]$Exe='F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe',[string]$TempDir='C:\Users\Max\AppData\Local\Temp\idforge-find')
$env:IDFORGE_DATA_DIR=$TempDir
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p=Start-Process -FilePath $Exe -PassThru; Start-Sleep 5
$root=[System.Windows.Automation.AutomationElement]::RootElement
$main=$null; for($i=0;$i -lt 10 -and -not $main;$i++){Start-Sleep -Milliseconds 500;$main=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))}
$btns=$main.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)))
foreach($b in $btns){ $n=$b.Current.Name; if($n -match 'About|Help|about|help'){ 'BTN: ['+$n+']' } }
$p.Kill()
