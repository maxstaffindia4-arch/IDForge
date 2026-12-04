# MSAA (oleacc) client for IDForge — real clicks without input injection.
# accDoDefaultAction fires the same handlers a mouse click would.
# NOTE: this PowerShell session cannot inject input (SetCursorPos/mouse_event
# fail with access denied), so UIA Invoke/Selection patterns that don't fire
# Click handlers are useless for nav — MSAA default actions do fire them.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class AccOle {
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid riid, [MarshalAs(UnmanagedType.IDispatch)] out object acc);
}
'@

function Get-MsaaRoot([IntPtr]$hwnd) {
    $iid = [Guid]"618736e0-3c3d-11cf-810c-00aa00389b71"
    $o = $null
    $hr = [AccOle]::AccessibleObjectFromWindow($hwnd, 0, [ref]$iid, [ref]$o)
    if ($hr -ne 0 -or $null -eq $o) { return $null }
    return $o
}

function Get-AccName($node) {
    try { return [string]$node.accName(0) } catch { return "" }
}
function Get-AccRole($node) {
    try { return [int]$node.accRole(0) } catch { return -1 }
}
function Get-AccChildCount($node) {
    try { return [int]$node.accChildCount } catch { return 0 }
}
function Get-AccChild($node, [int]$i) {
    try { return $node.accChild[$i] } catch { return $null }
}

# Depth-first search; $pred receives ($name,$role,$node) -> bool.
function Find-Msaa($node, [scriptblock]$pred, [int]$maxDepth = 22) {
    if ($null -eq $node -or $maxDepth -lt 0) { return $null }
    $nm = Get-AccName $node
    $rl = Get-AccRole $node
    if (& $pred $nm $rl $node) { return $node }
    $cc = Get-AccChildCount $node
    if ($cc -gt 0 -and $cc -lt 2000) {
        for ($i = 0; $i -lt $cc; $i++) {
            $c = Get-AccChild $node $i
            if ($null -ne $c) {
                $hit = Find-Msaa $c $pred ($maxDepth - 1)
                if ($hit) { return $hit }
            }
        }
    }
    return $null
}

function Invoke-Msaa($node) {
    if ($null -eq $node) { return $false }
    try { $node.accDoDefaultAction(0); return $true } catch { return $false }
}
