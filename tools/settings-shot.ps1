# Capture settings-final-<size>.png via PrintWindow (works without a visible
# desktop — CopyFromScreen fails when no foreground window exists).
param(
    [string]$Exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe",
    [string]$Shots = "F:\Web Design\ID Card Tool\docs\redesign\shots",
    [int]$W = 1280, [int]$H = 800, [string]$Tag = "1280x800"
)
$ErrorActionPreference = "Continue"   # UIA marshaling throws intermittently; retry loops tolerate it
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct RR { public int Left, Top, Right, Bottom; }
public static class W32 {
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RR r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr i, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RR r);
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]

function Find-ByAid($root, $aid) {
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $aid)))
}
function Find-Hyperlink($pattern) {
    $hls = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Hyperlink)))
    foreach ($h in $hls) { if ($h.Current.Name -match $pattern) { return $h } }
    return $null
}
function Resize-Client($proc, $w, $h) {
    $hw = $proc.MainWindowHandle
    if ([W32]::IsIconic($hw)) { [W32]::ShowWindow($hw, 9) | Out-Null; Start-Sleep -Milliseconds 400 }
    for ($try = 0; $try -lt 3; $try++) {
        $wr = New-Object RR; [W32]::GetWindowRect($hw, [ref]$wr) | Out-Null
        $cr = New-Object RR; [W32]::GetClientRect($hw, [ref]$cr) | Out-Null
        $dw = ($wr.Right - $wr.Left) - ($cr.Right - $cr.Left)
        $dh = ($wr.Bottom - $wr.Top) - ($cr.Bottom - $cr.Top)
        [W32]::SetWindowPos($hw, [IntPtr]::Zero, 60, 40, $w + $dw, $h + $dh, 0x0040) | Out-Null
        Start-Sleep -Milliseconds 700
        $cr2 = New-Object RR; [W32]::GetClientRect($hw, [ref]$cr2) | Out-Null
        if (($cr2.Right - $cr2.Left) -eq $w -and ($cr2.Bottom - $cr2.Top) -eq $h) { return }
    }
    $cr3 = New-Object RR; [W32]::GetClientRect($hw, [ref]$cr3) | Out-Null
    Write-Output "WARN: client size $($cr3.Right - $cr3.Left)x$($cr3.Bottom - $cr3.Top), wanted ${w}x${h}"
}
function Save-Shot-PrintWindow($proc, $file) {
    $hwnd = $proc.MainWindowHandle
    if ([W32]::IsIconic($hwnd)) { [W32]::ShowWindow($hwnd, 9) | Out-Null }
    [W32]::SetWindowPos($hwnd, [IntPtr](-1), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    Start-Sleep -Milliseconds 400
    $wr = New-Object RR; [W32]::GetWindowRect($hwnd, [ref]$wr) | Out-Null
    $w = $wr.Right - $wr.Left; $hh = $wr.Bottom - $wr.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    try {
        # PW_RENDERFULLCONTENT = 2 (Win8.1+): lets DWM/WPF render the frame
        $ok = [W32]::PrintWindow($hwnd, $hdc, 2)
        Write-Output "PrintWindow=$ok ${w}x${hh}"
    } finally { $g.ReleaseHdc($hdc); $g.Dispose() }
    [W32]::SetWindowPos($hwnd, [IntPtr](-2), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    $out = Join-Path $Shots $file
    $bmp.Save($out); $bmp.Dispose()
    Write-Output "saved $out"
}

# launch on a throwaway data dir, go to Settings, back up, screenshot
$dataDir = Join-Path $env:TEMP ("idforge-shot-" + $Tag)
if (Test-Path $dataDir) { Remove-Item $dataDir -Recurse -Force }
New-Item -ItemType Directory -Force $dataDir | Out-Null
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
$psi = New-Object System.Diagnostics.ProcessStartInfo $Exe
$psi.UseShellExecute = $false
$psi.EnvironmentVariables["IDFORGE_DATA_DIR"] = $dataDir
$p = [System.Diagnostics.Process]::Start($psi)
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 500
    $proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
    if ($proc -and $proc.MainWindowHandle -ne 0) { break }
}
Resize-Client $proc $W $H
# navigate: 'change in Settings' hyperlink on New card page
$hl = $null
for ($i = 0; $i -lt 25 -and -not $hl; $i++) {
    $hl = Find-Hyperlink "change in Settings"
    if (-not $hl) { Start-Sleep -Milliseconds 400 }
}
if (-not $hl) { throw "settings hyperlink not found" }
$hl.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 1500
# scroll sections to top for a clean shot
$sc = Find-ByAid $AE::RootElement "SettingsScroll"
try {
    $sp = $sc.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if ($sp) { $sp.SetScrollPercent(0,0) }
} catch { }
Start-Sleep -Milliseconds 400
# back up so the card shows the green state (matches other shots)
$bbn = Find-ByAid $AE::RootElement "BtnBackupNow"
if ($bbn) {
    try { $bbn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { }
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        try { $h = Find-ByAid $AE::RootElement "TxtBackupHeadline" } catch { $h = $null }
        if ($h -and $h.Current.Name -match "backed up") { break }
    }
}
$shotName = "settings-final-" + $Tag + ".png"
Save-Shot-PrintWindow $proc $shotName
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
