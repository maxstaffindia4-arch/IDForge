# Backup-pass screenshots from the PUBLISHED IDForge.exe (live data dir —
# backup writes are additive; the delete-old dialog is screenshotted but
# NEVER confirmed, and the restore shot uses a photo-less .idbackup which
# the app refuses before changing anything).
param(
    [string]$Exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe",
    [string]$Shots = "F:\Web Design\ID Card Tool\docs\redesign\shots",
    [string]$BackupSrc = "$env:LOCALAPPDATA\IDForge\backups"
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BL {
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr i, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
    public const uint LEFTDOWN = 0x02, LEFTUP = 0x04, WHEEL = 0x0800;
}
public struct RECT { public int Left,Top,Right,Bottom; }
public struct POINT { public int X,Y; }
'@
$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]

function Find-All($root, $name, $type) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    return $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Find-First($root, $name, $type) { return (Find-All $root $name $type) | Select-Object -First 1 }
function Find-ElRx($root, $pattern, $type) {
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    foreach ($e in $all) {
        if ($e.Current.Name -match $pattern) {
            $r = $e.Current.BoundingRectangle
            if (-not [double]::IsNaN($r.X) -and -not [double]::IsInfinity($r.X) -and $r.Width -ge 1) { return $e }
        }
    }
    return $null
}
function Find-El($root, $name, $type) {
    $el = Find-First $root $name $type
    if (-not $el) { return $null }
    $r = $el.Current.BoundingRectangle
    if ([double]::IsNaN($r.X) -or [double]::IsInfinity($r.X) -or $r.Width -lt 1) { return $null }
    return $el
}
function Wait-El($root, $name, $type, $tries = 30) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-El $root $name $type
        if ($el) { return $el }
        Start-Sleep -Milliseconds 500
    }
    return $null
}
function Invoke-El($el, $what) {
    if (-not $el) { throw "element not found: $what" }
    $ip = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    if (-not $ip) { throw "no InvokePattern on $what" }
    $ip.Invoke()
}
function Click-El($el, $what) {
    if (-not $el) { throw "element not found: $what" }
    $r = $el.Current.BoundingRectangle
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    $hwnd = (Get-Process -Id $el.Current.ProcessId).MainWindowHandle
    if ($hwnd) { [BL]::SetForegroundWindow($hwnd) | Out-Null }
    Start-Sleep -Milliseconds 150
    [BL]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 80
    [BL]::mouse_event([BL]::LEFTDOWN, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [BL]::mouse_event([BL]::LEFTUP, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 300
}
function Resize-Window($proc, $w, $h) {
    [BL]::SetWindowPos($proc.MainWindowHandle, [IntPtr]::Zero, 60, 40, $w, $h, 0x0040) | Out-Null
    Start-Sleep -Milliseconds 800
}
function Save-Shot($proc, $file) {
    $hwnd = $proc.MainWindowHandle
    if ([BL]::IsIconic($hwnd)) { [BL]::ShowWindow($hwnd, 9) | Out-Null }
    [BL]::SetWindowPos($hwnd, [IntPtr](-1), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    Start-Sleep -Milliseconds 400
    $cr = New-Object RECT; [BL]::GetClientRect($hwnd, [ref]$cr) | Out-Null
    $pt = New-Object POINT; [BL]::ClientToScreen($hwnd, [ref]$pt) | Out-Null
    $w = $cr.Right - $cr.Left; $h = $cr.Bottom - $cr.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen($pt.X, $pt.Y, 0, 0, $bmp.Size) }
    catch { $g.Dispose(); $bmp.Dispose(); Save-PrintWindow $hwnd $file "client"; return }
    $g.Dispose()
    [BL]::SetWindowPos($hwnd, [IntPtr](-2), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    Save-Bmp $bmp $file "${w}x${h} client"
}
function Save-Bmp($bmp, $file, $label) {
    $out = Join-Path $Shots $file
    $bmp.Save($out); $bmp.Dispose()
    Write-Output "saved $out  ($label)"
}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PW2 {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
    public const uint RENDERFULLCONTENT = 2;
}
'@
function Save-PrintWindow($hwnd, $file, $label) {
    $wr = New-Object RECT; [BL]::GetWindowRect($hwnd, [ref]$wr) | Out-Null
    $w = $wr.Right - $wr.Left; $h = $wr.Bottom - $wr.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [PW2]::PrintWindow($hwnd, $hdc, [PW2]::RENDERFULLCONTENT) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    Save-Bmp $bmp $file "${w}x${h} $label (PrintWindow)"
}
# Capture an arbitrary screen rect (dialogs / popups).
function Save-RectShot($rect, $file, $label) {
    $pad = 12
    $x = [int]$rect.X - $pad; $y = [int]$rect.Y - $pad
    $w = [int]$rect.Width + 2*$pad; $h = [int]$rect.Height + 2*$pad
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size) }
    catch {
        $g.Dispose(); $bmp.Dispose()
        Save-PrintWindow $script:DlgHwnd $file $label; return
    }
    $g.Dispose()
    Save-Bmp $bmp $file "${w}x${h} $label"
}
function Wait-WindowByName($procId, $pattern, $tries = 25) {
    for ($i = 0; $i -lt $tries; $i++) {
        $wins = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
        foreach ($w in $wins) {
            if ($w.Current.ProcessId -ne $procId) { continue }
            if ($w.Current.Name -match $pattern) { return $w }
            $kids = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
            foreach ($k in $kids) { if ($k.Current.Name -match $pattern) { return $k } }
        }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Click-DialogButton($dlg, $names) {
    foreach ($n in $names) {
        $b = $dlg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.AndCondition(
                (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $n)),
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)))))
        if ($b) { Invoke-El $b $n; return $true }
    }
    return $false
}
function Scroll-To-ElementRx($root, $pattern, $type) {
    for ($i = 0; $i -lt 14; $i++) {
        $el = Find-ElRx $root $pattern $type
        if ($el) { return $el }
        $r = $root.Current.BoundingRectangle
        $x = [int]($r.X + $r.Width * 0.6); $y = [int]($r.Y + $r.Height * 0.55)
        [BL]::SetCursorPos($x, $y) | Out-Null
        Start-Sleep -Milliseconds 120
        [BL]::mouse_event([BL]::WHEEL, 0, 0, [uint32]4294966936, [IntPtr]::Zero)  # wheel down (-360)
        Start-Sleep -Milliseconds 350
    }
    return $null
}
function Start-App([hashtable]$envVars) {
    Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe
    $psi.UseShellExecute = $false
    if ($envVars) { foreach ($k in $envVars.Keys) { $psi.EnvironmentVariables[$k] = $envVars[$k] } }
    $p = [System.Diagnostics.Process]::Start($psi)
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        $proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
        if ($proc -and $proc.MainWindowHandle -ne 0) { return $proc }
    }
    throw "app window did not appear"
}

# ---------- prep: a .idbackup with NO photos for the refusal shot ----------
# Built from a VACUUM INTO snapshot of the LIVE db so the schema always
# matches; PhotoCount=0 while the live db references photos -> refusal.
$noPhoto = Join-Path $env:TEMP "idforge_nophoto.idbackup"
$snapDb = Join-Path $env:TEMP "nophoto_snap.db"
$liveDb = Join-Path $env:LOCALAPPDATA "IDForge\idcard.db"
$py = @"
import sqlite3, zipfile, json, datetime, os
src = r'$liveDb'
out = r'$noPhoto'
snap = r'$snapDb'
if os.path.exists(snap): os.remove(snap)
c = sqlite3.connect(src)
c.execute("VACUUM INTO '" + snap.replace("'", "''") + "'")
c.close()
s = sqlite3.connect(snap)
uv = s.execute('PRAGMA user_version').fetchone()[0]
recs = s.execute('SELECT COUNT(*) FROM Employees').fetchone()[0]
s.close()
m = {'Format':'idforge-backup','Version':1,'CreatedAt':datetime.datetime.now().isoformat(),
     'SchemaVersion':uv,'RecordCount':recs,'PhotoCount':0,'CardImageCount':0,'IncludeCardImages':False}
if os.path.exists(out): os.remove(out)
z = zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED)
z.writestr('manifest.json', json.dumps(m))
z.write(snap,'db/idcard.db')
z.close()
os.remove(snap)
print('crafted', out, m)
"@
$pyFile = Join-Path $env:TEMP "make_nophoto.py"
[IO.File]::WriteAllText($pyFile, $py)
python $pyFile | Out-Null
Remove-Item $pyFile -ErrorAction SilentlyContinue
if (-not (Test-Path $noPhoto)) { throw "failed to craft no-photo backup" }
Write-Output "no-photo backup: $noPhoto"

# ---------- launch ----------
$proc = Start-App $null
Resize-Window $proc 1280 800
Start-Sleep -Seconds 2
$root = $AE::FromHandle($proc.MainWindowHandle)

# --- SHOT 1: nav rail backup card after a backup + status-bar message ---
$navBackup = Wait-El $root "Back up now" $CT::Button 20
if (-not $navBackup) { throw "nav Back up now not found" }
Invoke-El $navBackup "nav Back up now"
Start-Sleep -Milliseconds 3500   # .idbackup write + status message visible
Save-Shot $proc "backup-nav-1280x800.png"

# --- SHOT 2: Settings > Backup and restore (folder, count, size) ---
# RadioButton nav items expose no Invoke pattern and SelectionItem.Select()
# does not raise Click — use the "change in Settings" hyperlink instead.
$settingsLink = Find-ElRx $root "change in Settings" $CT::Hyperlink
if (-not $settingsLink) { throw "Settings hyperlink not found" }
Invoke-El $settingsLink "change in Settings"
Start-Sleep -Milliseconds 1500
$delBtn = Find-ElRx $root "Delete old backups" $CT::Button
if (-not $delBtn) { $delBtn = Scroll-To-ElementRx $root "Delete old backups" $CT::Button }
if (-not $delBtn) { throw "Delete old backups button not reachable" }
Start-Sleep -Milliseconds 600
Save-Shot $proc "settings-backup-1280x800.png"

# --- SHOT 3: Delete old backups confirmation listing files (NO confirm) ---
Invoke-El $delBtn "Delete old backups"
$dlg = Wait-WindowByName $proc.Id "Delete old backups"
if (-not $dlg) { throw "delete-old dialog did not appear" }
Start-Sleep -Milliseconds 500
$script:DlgHwnd = [IntPtr]$dlg.Current.NativeWindowHandle
Save-RectShot $dlg.Current.BoundingRectangle "settings-delete-old-1280x800.png" "dialog"
# dismiss WITHOUT deleting — Cancel is the safe button
if (-not (Click-DialogButton $dlg @("Cancel", "Close"))) {
    # last resort: Esc via focused window
    [BL]::SetForegroundWindow($proc.MainWindowHandle) | Out-Null
}
Start-Sleep -Milliseconds 500
# ensure dialog really closed; if Cancel name differs, click first button that isCancel
$dlg2 = Wait-WindowByName $proc.Id "Delete old backups" 3
if ($dlg2) {
    $btns = $dlg2.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)))
    foreach ($b in $btns) { if ($b.Current.Name -notmatch "Delete") { Invoke-El $b $b.Current.Name; break } }
    Start-Sleep -Milliseconds 500
}

# --- SHOT 4: Backup manager window (lists .idbackup files + actions) ---
# Settings "Restore…" now opens the Backup manager instead of the file
# dialog directly. The common file dialog can't be driven when the session
# has no interactive input, so the app is launched with IDFORGE_RESTORE_FILE
# pointing at the no-photo backup — "Restore from file…" inside the manager
# picks it up without showing the dialog.
Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
$proc = Start-App @{ IDFORGE_RESTORE_FILE = $noPhoto }
Resize-Window $proc 1280 800
Start-Sleep -Seconds 2
$root = $AE::FromHandle($proc.MainWindowHandle)
$settingsLink = Find-ElRx $root "change in Settings" $CT::Hyperlink
if (-not $settingsLink) { throw "Settings hyperlink not found (shot 4)" }
Invoke-El $settingsLink "change in Settings"
Start-Sleep -Milliseconds 1500
$restoreBtn = Find-ElRx $root "Restore…" $CT::Button
if (-not $restoreBtn) { throw "Restore button not found (shot 4)" }
Invoke-El $restoreBtn "Restore…"
$mgr = Wait-WindowByName $proc.Id "Backup manager" 25
if (-not $mgr) { throw "backup manager did not appear" }
Start-Sleep -Milliseconds 1500   # background inspect fills detail columns
$script:DlgHwnd = [IntPtr]$mgr.Current.NativeWindowHandle
Save-RectShot $mgr.Current.BoundingRectangle "backup-manager-1280x800.png" "window"

# --- SHOT 5: restore refusal dialog (photo-less backup) ---
$fromFile = Find-ElRx $mgr "Restore from file" $CT::Button
if (-not $fromFile) { throw "Restore from file button not found in manager" }
Invoke-El $fromFile "Restore from file"
Start-Sleep -Milliseconds 1500

# restore confirm dialog -> "Back up, then restore"
$confirm = Wait-WindowByName $proc.Id "Restore backup"
if (-not $confirm) { throw "restore confirm dialog did not appear" }
Click-DialogButton $confirm @("Back up, then restore") | Out-Null
Start-Sleep -Milliseconds 3000   # safety backup + problem scan

# refusal error dialog ("Restore" window, heading "Restore failed")
$errDlg = Wait-WindowByName $proc.Id "Restore"
if (-not $errDlg) { throw "refusal dialog did not appear" }
Start-Sleep -Milliseconds 400
$script:DlgHwnd = [IntPtr]$errDlg.Current.NativeWindowHandle
Save-RectShot $errDlg.Current.BoundingRectangle "restore-refusal-1280x800.png" "dialog"
Click-DialogButton $errDlg @("Close", "OK") | Out-Null
Start-Sleep -Milliseconds 500

# dismiss the still-open Backup manager
$mgr2 = Wait-WindowByName $proc.Id "Backup manager" 5
if ($mgr2) {
    $closeBtn = Find-El $mgr2 "Close" $CT::Button
    if ($closeBtn) { Invoke-El $closeBtn "Close" }
}

Write-Output "DONE"
