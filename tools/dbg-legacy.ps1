# Try LegacyIAccessiblePattern.DoDefaultAction (pattern id 10018) on a UIA element.
param([string]$Aid = "NavRecords")
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p = Get-Process IDForge | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "no IDForge"; exit 1 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$nav = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Aid)))
if (-not $nav) { Write-Output "$Aid not found"; exit 1 }
# construct AutomationPattern via its protected ctor
$flags = [System.Reflection.BindingFlags]'Instance,NonPublic'
$ctor = [System.Windows.Automation.AutomationPattern].GetConstructors($flags) |
    Where-Object { $_.GetParameters().Count -eq 1 } | Select-Object -First 1
Write-Output "ctor: $($ctor)"
$pat = $ctor.Invoke(@(10018))
try {
    $lp = $nav.GetCurrentPattern($pat)
    Write-Output "pattern: $($lp.GetType().FullName)"
    $prop = $lp.GetType().GetProperty('Current')
    $cur = $prop.GetValue($lp)
    $defAct = $cur.GetType().GetProperty('DefaultAction').GetValue($cur)
    Write-Output "default action: $defAct"
    $lp.DoDefaultAction()
    Write-Output "DoDefaultAction invoked"
} catch {
    Write-Output "err: $($_.Exception.Message)"
}
Start-Sleep -Milliseconds 1200
$pg = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PageRecords')))
$pgs = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PageSettings')))
Write-Output "PageRecords=$(if($pg){'yes off=' + $pg.Current.IsOffscreen}else{'no'}) PageSettings=$(if($pgs){'yes off=' + $pgs.Current.IsOffscreen}else{'no'})"
