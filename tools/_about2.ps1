$env:IDFORGE_DATA_DIR='C:\Users\Max\AppData\Local\Temp\idforge-about2'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p=Start-Process -FilePath 'F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe' -PassThru
Start-Sleep 6
$root=[System.Windows.Automation.AutomationElement]::RootElement
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))
'main windows: '+$wins.Count
$main=$wins | Where-Object {$_.Current.Name -match 'New card'} | Select-Object -First 1
if(-not $main){$main=$wins[0]}
$ab=$main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NavAbout')))
if($ab){ 'found NavAbout: '+$ab.Current.Name; $ab.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } else { 'no NavAbout id' }
Start-Sleep 1
$wins2=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$p.Id)))
'windows now: '+$wins2.Count
foreach($w in $wins2){ '  win: '+$w.Current.Name }
$p.Kill()
