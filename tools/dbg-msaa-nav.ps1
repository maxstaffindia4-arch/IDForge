# Probe: find nav items via MSAA and fire accDoDefaultAction.
. "$PSScriptRoot\msaa-lib.ps1"
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p = Get-Process IDForge -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output "no IDForge"; exit 1 }
$hw = $p.MainWindowHandle
$root = Get-MsaaRoot $hw
if (-not $root) { Write-Output "no msaa root"; exit 1 }

# dump candidate nodes: name like nav labels
$names = @("New card","Batch","Records","Settings","Help","About")
$found = @{}
foreach ($n in $names) {
    $hit = Find-Msaa $root { param($nm,$rl,$node)
        $nm -match "^$([regex]::Escape($n))" -and $rl -ge 0 } 30
    # simpler: search exact-ish by name
}
# do a targeted DFS collecting name/role for anything named like nav items
$script:hits = @()
function Walk($node, $depth) {
    if ($null -eq $node -or $depth -gt 25) { return }
    $nm = Get-AccName $node; $rl = Get-AccRole $node
    if ($nm -match "New card|Batch|Records|Settings|Help|About") {
        $script:hits += [pscustomobject]@{ Name=$nm; Role=$rl; Depth=$depth; Node=$node }
    }
    $cc = Get-AccChildCount $node
    if ($cc -gt 0 -and $cc -lt 2000) {
        for ($i=0; $i -lt $cc; $i++) {
            $c = Get-AccChild $node $i
            if ($null -ne $c) { Walk $c ($depth+1) }
        }
    }
}
Walk $root 0
$script:hits | ForEach-Object { Write-Output ("name='{0}' role={1} depth={2}" -f $_.Name,$_.Role,$_.Depth) }
