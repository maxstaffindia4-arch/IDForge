# Captures the already-open "Manage batches" dialog from the running
# published IDForge.exe. The dialog must be open on screen (opened manually
# or via UIA) — this script only screenshots, it does not drive input.
param(
    [string]$Exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe",
    [string]$Out = "F:\Web Design\ID Card Tool\docs\redesign\shots\batch-fix5-manage-1280x800.png"
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LL2 {
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
    public const uint RENDERFULLCONTENT = 2;
}
public struct RECT { public int Left,Top,Right,Bottom; }
'@
$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]

$proc = Get-Process IDForge -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { throw "IDForge is not running" }

# find the Manage batches dialog — modal dialogs appear nested under the
# owner window in the UIA tree, not as root children
$wins = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
$main = $null
foreach ($w in $wins) {
    if ($w.Current.ProcessId -eq $proc.Id -and $w.Current.Name -like "IDForge*") { $main = $w }
}
$dlg = $null
if ($main) {
    $kids = $main.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
    foreach ($k in $kids) { if ($k.Current.Name -like "Manage batches*") { $dlg = $k; break } }
}
if (-not $dlg) {
    foreach ($w in $wins) {
        if ($w.Current.ProcessId -eq $proc.Id -and $w.Current.Name -like "Manage batches*") { $dlg = $w; break }
    }
}
if (-not $dlg) {
    Write-Output "Manage batches window not found; process windows:"
    foreach ($w in $wins) { if ($w.Current.ProcessId -eq $proc.Id) { Write-Output ("  '" + $w.Current.Name + "'") } }
    throw "dialog not open"
}
Write-Output ("found dialog: '" + $dlg.Current.Name + "' rect=" + $dlg.Current.BoundingRectangle)

# capture the dialog's screen rect; PrintWindow fallback if screen DC unavailable
$r = $dlg.Current.BoundingRectangle
$w = [int]$r.Width; $h = [int]$r.Height
$pad = 16
$bmp = New-Object System.Drawing.Bitmap ($w + 2*$pad), ($h + 2*$pad)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$ok = $false
try {
    $g.CopyFromScreen([int]($r.X - $pad), [int]($r.Y - $pad), 0, 0, $bmp.Size)
    $ok = $true
} catch { }
if (-not $ok) {
    $g.Dispose(); $bmp.Dispose()
    $hwnd = [IntPtr]::Zero
    try { $hwnd = [IntPtr]$dlg.Current.NativeWindowHandle } catch { }
    if ($hwnd -eq [IntPtr]::Zero) { throw "no hwnd for dialog" }
    $wr = New-Object RECT; [LL2]::GetWindowRect($hwnd, [ref]$wr) | Out-Null
    $bw = $wr.Right - $wr.Left; $bh = $wr.Bottom - $wr.Top
    $bmp = New-Object System.Drawing.Bitmap $bw, $bh
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [LL2]::PrintWindow($hwnd, $hdc, [LL2]::RENDERFULLCONTENT) | Out-Null
    $g.ReleaseHdc($hdc)
}
$g.Dispose()
$bmp.Save($Out)
$bmp.Dispose()
Write-Output "saved $Out"
