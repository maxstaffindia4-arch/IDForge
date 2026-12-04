Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
$proc=Get-Process IDForge -ErrorAction SilentlyContinue | Select-Object -First 1
if(-not $proc){'no proc';exit}
$wins=$root.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)))
'proc '+$proc.Id+' windows: '+$wins.Count
foreach($w in $wins){ '  ['+$w.Current.NativeWindowHandle+'] "'+$w.Current.Name+'"' }
