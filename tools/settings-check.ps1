# Settings parity live verification (SETTINGS_VISUAL_PARITY_PLAN).
# Drives the PUBLISHED IDForge.exe via UI Automation on a throwaway
# IDFORGE_DATA_DIR (one fresh dir per window size), checks every plan item,
# and captures docs/redesign/shots/settings-final-<size>.png.
# Never touches the live DB.
param(
    [string]$Exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe",
    [string]$Shots = "F:\Web Design\ID Card Tool\docs\redesign\shots",
    [int]$Size = 0    # 0 = all three, else 1280 / 1000 / 860
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LL {
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr i, int x,int y,int cx,int cy,uint f);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
}
public struct RECT { public int Left,Top,Right,Bottom; }
public struct POINT { public int X,Y; }
'@
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct W32POINT { public int X,Y; }
public static class U32 {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int d, IntPtr e);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(W32POINT p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll",SetLastError=true)] public static extern int SetWindowLong(IntPtr h,int i,int v);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    public const uint LEFTDOWN = 0x02, LEFTUP = 0x04, WHEEL = 0x0800;
    public const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;
}
'@
Add-Type -AssemblyName System.Windows.Forms

$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]
$script:Pass = 0; $script:Fail = 0
function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:Pass++; Write-Output "  PASS  $what" }
    else     { $script:Fail++; Write-Output "  FAIL  $what" }
}
function Info([string]$what) { Write-Output "  ....  $what" }

function Get-App {
    $p = Get-Process IDForge -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { throw "IDForge not running" }
    return $p
}
function Root-El($proc) { return $AE::FromHandle($proc.MainWindowHandle) }
function Find-El($root, $name, $type) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Find-All-El($root, $name, $type) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    return $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Find-ByAid($root, $aid, $type) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $aid)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Find-ByAidAny($root, $aid) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $aid)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Find-NameMatch($root, $pattern, $type) {
    # regex on accessible Name (avoids ellipsis/encoding issues in this file)
    $els = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    foreach ($el in $els) { if ($el.Current.Name -match $pattern) { return $el } }
    return $null
}
function Wait-El($root, $name, $type, $tries = 20) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-El $root $name $type
        if ($el) { return $el }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Wait-ByAid($root, $aid, $type, $tries = 20) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-ByAid $root $aid $type
        if ($el) { return $el }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Wait-ByAidAny($root, $aid, $tries = 20) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-ByAidAny $root $aid
        if ($el) { return $el }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Wait-WindowLike($pattern, $tries = 25) {
    for ($i = 0; $i -lt $tries; $i++) {
        $wins = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
        foreach ($w in $wins) {
            if ($w.Current.Name -match $pattern) { return $w }
            $kids = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
            foreach ($k in $kids) { if ($k.Current.Name -match $pattern) { return $k } }
        }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Activate-App($proc) {
    if ([U32]::GetForegroundWindow() -eq $proc.MainWindowHandle) { return }
    $wr = New-Object RECT
    [LL]::GetWindowRect($proc.MainWindowHandle, [ref]$wr) | Out-Null
    $tx = [int](($wr.Left + $wr.Right) / 2); $ty = $wr.Top + 14
    [U32]::SetCursorPos($tx, $ty) | Out-Null
    Start-Sleep -Milliseconds 150
    [U32]::mouse_event([U32]::LEFTDOWN,0,0,0,[IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [U32]::mouse_event([U32]::LEFTUP,0,0,0,[IntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}
function Click-El($el, $what) {
    if (-not $el) { throw "element not found: $what" }
    # Input injection is unavailable in this session — use UIA patterns only.
    try {
        $ip = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        if ($ip) { $ip.Invoke(); return }
    } catch { }
    try {
        $tp = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($tp) { $tp.Toggle(); return }
    } catch { }
    try {
        $sip = $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        if ($sip) { $sip.Select(); return }
    } catch { }
    # RadioButton nav: focus + posted Space (ButtonBase handles Space -> Click)
    try {
        $el.SetFocus()
        Start-Sleep -Milliseconds 250
        Send-Space
        return
    } catch { }
    throw "no usable pattern on $what"
}
function Invoke-El($el, $what) {
    if (-not $el) { throw "element not found: $what" }
    try {
        $ip = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        if ($ip) { $ip.Invoke(); return }
    } catch { }
    try {
        $si = $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        if ($si) { $si.Select(); return }
    } catch { }
    throw "no invoke/select pattern on $what"
}
function Set-Text($el, $text) {
    $vp = $null
    try { $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern) } catch { }
    if (-not $vp) { throw "no ValuePattern" }
    $vp.SetValue($text)
}
function Send-Key([IntPtr]$vk, [int]$scan) {
    # Posted keys carry a realistic scan code in lParam; WPF maps VK->Key from wParam.
    $h = Get-App
    $lpDn = [IntPtr](1 -bor ($scan -shl 16))
    $lpUp = [IntPtr](1 -bor ($scan -shl 16) -bor 0xC0000000)
    [U32]::PostMessage($h.MainWindowHandle, [U32]::WM_KEYDOWN, $vk, $lpDn) | Out-Null
    Start-Sleep -Milliseconds 70
    [U32]::PostMessage($h.MainWindowHandle, [U32]::WM_KEYUP,   $vk, $lpUp) | Out-Null
}
function Send-Space()  { Send-Key ([IntPtr]0x20) 0x39 }
function Send-Escape() { Send-Key ([IntPtr]0x1B) 0x01 }
function Send-CtrlKey([int]$vk, [int]$scan) {
    # Ctrl down -> key down/up -> Ctrl up, all posted to the main window.
    $h = Get-App
    $hw = $h.MainWindowHandle
    $lp = [IntPtr](1 -bor (0x1D -shl 16))          # Ctrl scancode
    $lpUp = [IntPtr](1 -bor (0x1D -shl 16) -bor 0xC0000000)
    [U32]::PostMessage($hw, [U32]::WM_KEYDOWN, [IntPtr]0x11, $lp) | Out-Null
    Start-Sleep -Milliseconds 60
    $lpK = [IntPtr](1 -bor ($scan -shl 16))
    $lpKUp = [IntPtr](1 -bor ($scan -shl 16) -bor 0xC0000000)
    [U32]::PostMessage($hw, [U32]::WM_KEYDOWN, [IntPtr]$vk, $lpK) | Out-Null
    Start-Sleep -Milliseconds 70
    [U32]::PostMessage($hw, [U32]::WM_KEYUP,   [IntPtr]$vk, $lpKUp) | Out-Null
    Start-Sleep -Milliseconds 60
    [U32]::PostMessage($hw, [U32]::WM_KEYUP,   [IntPtr]0x11, $lpUp) | Out-Null
}

function Resize-Client($proc, $w, $h) {
    # size the CLIENT area to exactly w x h (SetWindowPos sizes the frame)
    $wr = New-Object RECT; [LL]::GetWindowRect($proc.MainWindowHandle, [ref]$wr) | Out-Null
    $cr = New-Object RECT; [LL]::GetClientRect($proc.MainWindowHandle, [ref]$cr) | Out-Null
    $dw = ($wr.Right - $wr.Left) - ($cr.Right - $cr.Left)
    $dh = ($wr.Bottom - $wr.Top) - ($cr.Bottom - $cr.Top)
    [LL]::SetWindowPos($proc.MainWindowHandle, [IntPtr]::Zero, 60, 40,
        $w + $dw, $h + $dh, 0x0040) | Out-Null
    Start-Sleep -Milliseconds 900
}
function Save-Shot($proc, $file) {
    $hwnd = $proc.MainWindowHandle
    if ([LL]::IsIconic($hwnd)) { [LL]::ShowWindow($hwnd, 9) | Out-Null }
    [LL]::SetWindowPos($hwnd, [IntPtr](-1), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    Start-Sleep -Milliseconds 400
    $cr = New-Object RECT; [LL]::GetClientRect($hwnd, [ref]$cr) | Out-Null
    $pt = New-Object POINT; [LL]::ClientToScreen($hwnd, [ref]$pt) | Out-Null
    $w = $cr.Right - $cr.Left; $h = $cr.Bottom - $cr.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen($pt.X, $pt.Y, 0, 0, $bmp.Size) }
    catch { $g.Dispose(); $bmp.Dispose(); Write-Output "WARN: shot failed $file"; return }
    $g.Dispose()
    [LL]::SetWindowPos($hwnd, [IntPtr](-2), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    $out = Join-Path $Shots $file
    $bmp.Save($out); $bmp.Dispose()
    Write-Output "saved $out"
}
function Start-App([string]$dataDir) {
    Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe
    $psi.UseShellExecute = $false
    if ($dataDir) { $psi.EnvironmentVariables["IDFORGE_DATA_DIR"] = $dataDir }
    $p = [System.Diagnostics.Process]::Start($psi)
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 500
        $proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
        if ($proc -and $proc.MainWindowHandle -ne 0) { return $proc }
    }
    throw "app window did not appear"
}
function Stop-App { Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 600 }

function Find-AnyEl($root, $key) {
    # AutomationId first, then Buttons (exact then regex — button labels carry
    # ellipsis), then Text. Button-before-Text matters: "Clear all data" is
    # both a label TextBlock and a button whose name is "Clear all data…".
    $el = Find-ByAidAny $root $key
    if ($el) { return $el }
    $el = Find-El $root $key $CT::Button
    if ($el) { return $el }
    $el = Find-NameMatch $root $key $CT::Button
    if ($el) { return $el }
    $el = Find-El $root $key $CT::Text
    if ($el) { return $el }
    return Find-NameMatch $root $key $CT::Text
}

# Scroll PageSettings until $key's element is on screen (or give up).
function Ensure-UiaVisible($root, $key, $tries = 14) {
    $page = $null
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-AnyEl $root $key
        if ($el -and -not $el.Current.IsOffscreen) { return $el }
        if (-not $page) {
            $page = Find-ByAidAny $root "SettingsScroll"
            if (-not $page) { $page = Find-ByAidAny $root "PageSettings" }
        }
        $scrolled = $false
        if ($page) {
            try {
                $sp = $page.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                if ($sp -and $sp.Current.VerticalScrollPercent -lt 99) {
                    $sp.Scroll([System.Windows.Automation.ScrollAmount]::LargeIncrement)
                    $scrolled = $true
                }
            } catch { }
        }
        if (-not $scrolled) {
            # wheel over the page centre
            $r = $page.Current.BoundingRectangle
            if (-not [double]::IsNaN($r.X)) {
                [U32]::SetCursorPos([int]($r.X + $r.Width/2), [int]($r.Y + $r.Height/2)) | Out-Null
                [U32]::mouse_event([U32]::WHEEL, 0, 0, -240, [IntPtr]::Zero)
            }
        }
        Start-Sleep -Milliseconds 350
    }
    return Find-AnyEl $root $key
}

function Wait-Settings($tries = 25) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-ByAidAny $AE::RootElement "SettingsScroll"
        if ($el -and -not $el.Current.IsOffscreen) { return $el }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Wait-Records($tries = 25) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-ByAidAny $AE::RootElement "PageRecords"
        if ($el -and -not $el.Current.IsOffscreen) { return $el }
        Start-Sleep -Milliseconds 400
    }
    return $null
}
function Find-Hyperlink($pattern) {
    $hls = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Hyperlink)))
    foreach ($h in $hls) { if ($h.Current.Name -match $pattern) { return $h } }
    return $null
}
function Invoke-Hyperlink($pattern, $what) {
    for ($i = 0; $i -lt 20; $i++) {
        $hl = Find-Hyperlink $pattern
        if ($hl) {
            try {
                $hl.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                return $true
            } catch { }
        }
        Start-Sleep -Milliseconds 400
    }
    Write-Output "WARN: hyperlink '$what' not found/invokable"
    return $false
}
function Go-Settings() {
    # Only UIA-reachable nav: 'change in Settings' hyperlink on New card page.
    # (Input injection is dead this session; nav RadioButtons don't fire Click
    #  via UIA patterns.) Caller must be on the New card page.
    [void](Invoke-Hyperlink "change in Settings" "GoSettings")
    $sc = Wait-Settings
    if (-not $sc) { throw "Settings page never appeared" }
    Start-Sleep -Milliseconds 600
    return $AE::RootElement
}
function Go-Records() {
    # New card page -> enter an existing employee's UID -> 'Open record'
    # hyperlink appears -> Invoke -> Records page with that row selected.
    $uid = Find-ByAidAny $AE::RootElement "TxtUid"
    if (-not $uid) { throw "TxtUid not found (not on New card page?)" }
    Set-Text $uid "810000001"
    Start-Sleep -Milliseconds 800
    [void](Invoke-Hyperlink "Open record" "OpenRecord")
    $pg = Wait-Records
    if (-not $pg) { throw "Records page never appeared" }
    Start-Sleep -Milliseconds 800
    return $AE::RootElement
}
function Select-ComboItem($root, $combo, [string]$match) {
    # ComboBox items live in a popup — expand, then search the whole app tree.
    $ec = $null
    try { $ec = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern) } catch { }
    if ($ec) { try { $ec.Expand(); Start-Sleep -Milliseconds 500 } catch { } }
    $found = $false
    for ($i = 0; $i -lt 10 -and -not $found; $i++) {
        # dropdown popup is a separate top-level window — search the desktop
        $items = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ListItem)))
        foreach ($li in $items) {
            if ($li.Current.Name -match $match) {
                try {
                    $li.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $found = $true; break
                } catch { }
            }
        }
        if (-not $found) { Start-Sleep -Milliseconds 300 }
    }
    if ($ec) { try { $ec.Collapse() } catch { } }
    Start-Sleep -Milliseconds 500
    return $found
}
function Element-Text($el) {
    if (-not $el) { return "" }
    try { return $el.Current.Name } catch { return "" }
}
function Find-ToggleByName($root, $name) {
    $els = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)))
    foreach ($el in $els) {
        try {
            $tp = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
            if ($tp) { return $el }
        } catch { }
    }
    return $null
}

# ---------- per-size run ----------
function Seed-Employee([string]$dataDir) {
    # one employee so the New card 'Open record' hyperlink can reach Records
    $db = Join-Path $dataDir "idcard.db"
    for ($i = 0; $i -lt 40 -and -not (Test-Path $db); $i++) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Path $db)) { throw "idcard.db not created" }
    Start-Sleep -Milliseconds 800
    $py = @"
import sqlite3, datetime
conn = sqlite3.connect(r"$($db -replace '\\','/')")
c = conn.cursor()
c.execute("INSERT INTO Employees (Uid,Name,BloodGroup,Position,ContractType,CreatedAt) VALUES (?,?,?,?,?,?)",
          ("810000001","Test Person","O+","Tester","Permanent",
           datetime.datetime.utcnow().isoformat()+"Z"))
conn.commit(); conn.close()
print("seeded")
"@
    $tmp = [IO.Path]::GetTempFileName() + ".py"
    [IO.File]::WriteAllText($tmp, $py)
    python $tmp | Out-Null
    Remove-Item $tmp -ErrorAction SilentlyContinue
}

function Run-Size([int]$w, [int]$h, [string]$tag) {
    Write-Output "===== ${w}x${h} ====="
    $dataDir = Join-Path $env:TEMP ("idforge-settings-" + $tag)
    Stop-App
    if (Test-Path $dataDir) { Remove-Item $dataDir -Recurse -Force }
    New-Item -ItemType Directory -Force $dataDir | Out-Null

    # --- launch 0: create DB, seed one employee ---
    $proc = Start-App $dataDir
    Stop-App
    Seed-Employee $dataDir

    # ================= launch R: Records Data tools check =================
    # (must run on the New card landing page — the only UIA path to Records
    #  is the 'Open record' hyperlink, which needs a duplicate UID.)
    $proc = Start-App $dataDir
    Resize-Client $proc $w $h
    $root = Go-Records
    $dt = Find-ByAidAny $root "BtnDataTools"
    Check ($null -ne $dt) "Records: Data tools button present"
    if ($dt) { Click-El $dt "Data tools"; Start-Sleep -Milliseconds 900 }
    $menuItem = Find-ByAidAny $AE::RootElement "BtnMenuBackupNow"
    $popup = $null
    if ($menuItem) {
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $node = $menuItem
        while ($node) {
            if ($node.Current.ControlType -eq $CT::Window) { $popup = $node; break }
            $node = $walker.GetParent($node)
        }
    }
    $ca = $null
    if ($popup) {
        Check $true "Data tools popup window found"
        $ca = Find-NameMatch $popup "^Clear all data" $CT::Button
    } else {
        Check $false "Data tools popup window found (menu item BtnMenuBackupNow not located)"
    }
    Check ($null -eq $ca) "Clear all data NOT in Records Data tools"
    if ($dt) { Click-El $dt "Data tools"; Start-Sleep -Milliseconds 500 }  # toggle closed
    Stop-App

    # ================= launch S1: Settings checks, never-backed-up =================
    $proc = Start-App $dataDir
    Resize-Client $proc $w $h
    [void](Go-Settings)
    $root = $AE::FromHandle($proc.MainWindowHandle)

    # contents list: fixed left column, shown >=1000 px, hidden below (S2).
    # TOC no longer scrolls, so IsOffscreen is honest at any scroll position.
    $tocBtns = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button))) |
        Where-Object { $_.Current.Name -in @("Issuing","Saved files","New card defaults","Backup & restore","Data protection") })
    $tocVisible = @($tocBtns | Where-Object { -not $_.Current.IsOffscreen }).Count
    if ($w -ge 1000) {
        Check ($tocVisible -ge 5) "contents list shown at ${w}px ($tocVisible/5 entries visible)"
    } else {
        Check ($tocBtns.Count -eq 0) "contents list hidden at ${w}px (found $($tocBtns.Count))"
    }

    foreach ($s in @("SecIssuing","SecSavedFiles","SecNewCardDefaults","SecBackup","SecDataProtection")) {
        $el = Ensure-UiaVisible $root $s
        Check ($null -ne $el -and -not $el.Current.IsOffscreen) "section $s visible"
    }

    # section controls present
    $need = @(
        "SetConfirmSwitch","SetPdfSwitch",
        "TxtSaveFolderBox","TxtBackupFolderBox",
        "SetContractCombo","SetPrintDateCombo","SetBgCombo",
        "BtnBackupNow","BtnBackupAs",
        "TxtDeletedRecordsInfo"
    )
    foreach ($aid in $need) {
        $el = Ensure-UiaVisible $root $aid
        Check ($null -ne $el) "control $aid present"
    }
    foreach ($pat in @("Clear all data","Restore from a backup","Restore\u2026","Open deleted records","Back up now","Save backup as")) {
        $el = Ensure-UiaVisible $root $pat
        Check ($null -ne $el) "button '$pat' present"
    }

    # UX-pilot parity additions: ON THIS PAGE header, locked re-issue row,
    # Issuing TOC item highlighted by default.
    if ($w -ge 1000) {
        $tocHead = Find-NameMatch $root "^ON THIS PAGE" $CT::Text
        Check ($null -ne $tocHead) "TOC header 'ON THIS PAGE' present"
    }
    $lockRow = Find-ToggleByName $root "Always confirm re-issues"
    $lockOff = $false
    if ($lockRow) {
        try {
            $en = $lockRow.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
            $lockOff = ($en -and -not $lockRow.Current.IsEnabled)
        } catch { $lockOff = -not $lockRow.Current.IsEnabled }
    }
    Check ($null -ne $lockRow -and $lockOff) "locked 'Always confirm re-issues' row present + disabled"

    # no About section/link inside the sections column (nav-rail About is out
    # of scope); no plain Save button; version text present.
    $scope = Find-ByAidAny $root "SettingsScroll"
    if (-not $scope) { $scope = $root }
    $about = Find-NameMatch $scope "^About" $CT::Text
    if (-not $about) { $about = Find-NameMatch $scope "^About" $CT::Button }
    if (-not $about) { $about = Find-NameMatch $scope "^About" $CT::Hyperlink }
    Check ($null -eq $about) "no About element on Settings"
    $saveBtn = Find-NameMatch $scope "^Save$" $CT::Button
    Check ($null -eq $saveBtn) "no plain Save button"
    $verEl = Find-ByAidAny $root "TxtStatusVersion"
    Check ($null -ne $verEl -and $verEl.Current.Name -match "IDForge \d+\.\d+") "version shown: $($verEl.Current.Name)"

    # backup status: never backed up
    $hl = Ensure-UiaVisible $root "TxtBackupHeadline"
    Check ((Element-Text $hl) -match "No backup yet") "backup state: never backed up ('$($hl.Current.Name)')"

    # folder field: empty -> resets to default (Save cards to)
    $box = Find-ByAidAny $root "TxtSaveFolderBox"
    $defSave = [Environment]::GetFolderPath("MyDocuments") + "\IDForge Cards"
    Set-Text $box ""
    $other = Find-ByAidAny $root "SetContractCombo"
    try { $other.SetFocus() } catch { }
    Start-Sleep -Milliseconds 700
    $vp = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    Check ($vp.Current.Value -eq $defSave) "Save cards to resets to default on empty ('{$($vp.Current.Value)})'"

    # folder field: unusable path -> error line + old path kept
    Set-Text $box "Z:\idforge-definitely-missing\cards"
    try { $other.SetFocus() } catch { }
    Start-Sleep -Milliseconds 700
    $err = Find-ByAidAny $root "TxtSaveFolderError"
    $errVis = ($null -ne $err) -and (-not $err.Current.IsOffscreen)
    $vp2 = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    Check ($errVis -and $vp2.Current.Value -eq $defSave) "Save cards to: error line + path kept ('$($vp2.Current.Value)')"

    # folder field: empty -> resets to default (Backup folder)
    $bbox = Find-ByAidAny $root "TxtBackupFolderBox"
    $defBak = Join-Path $dataDir "backups"
    Set-Text $bbox ""
    try { $other.SetFocus() } catch { }
    Start-Sleep -Milliseconds 700
    $vp3 = $bbox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    Check ($vp3.Current.Value -eq $defBak) "Backup folder resets to default on empty ('$($vp3.Current.Value)')"

    # print date: fixed mode reveals the DatePicker
    $pdc = Find-ByAidAny $root "SetPrintDateCombo"
    $fixedOk = Select-ComboItem $root $pdc "Fixed"
    Check $fixedOk "print date combo: selected 'Fixed date...'"
    $dp = Ensure-UiaVisible $root "DpSetPrintDate"
    $dpVis = ($null -ne $dp) -and (-not $dp.Current.IsOffscreen)
    Check $dpVis "print date: fixed mode shows DatePicker"
    # back to today
    [void](Select-ComboItem $root $pdc "Today")

    # saved message: toggle PDF switch -> status message -> clears ~3s
    $tg = Find-ToggleByName $root "Also save a PDF"
    Check ($null -ne $tg) "PDF switch found"
    if ($tg) {
        $tp = $tg.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $before = $tp.Current.ToggleState
        $tp.Toggle()
        Start-Sleep -Milliseconds 400
        $after = $null
        try { $after = $tp.Current.ToggleState } catch { }
        Info "PDF switch toggle: $before -> $after"
        # PnlStatusMsg (StackPanel) has no UIA peer — use TxtStatusMsg itself:
        # it leaves the tree / goes offscreen when the panel collapses.
        $msg = $null; $msgText = ""
        for ($i = 0; $i -lt 12; $i++) {
            Start-Sleep -Milliseconds 300
            $msg = Find-ByAidAny $root "TxtStatusMsg"
            if ($msg -and -not $msg.Current.IsOffscreen) {
                $msgText = Element-Text $msg
                if ($msgText -match "Setting saved") { break }
            }
        }
        Check ($msgText -match "Setting saved: Also save a PDF") "saved message shown ('$msgText')"
        $cleared = $false
        for ($i = 0; $i -lt 25; $i++) {
            Start-Sleep -Milliseconds 400
            $msg = Find-ByAidAny $root "TxtStatusMsg"
            if (-not $msg -or $msg.Current.IsOffscreen -or
                $msg.Current.Name -notmatch "Setting saved") { $cleared = $true; break }
        }
        Check $cleared "saved message cleared after ~3s"
    }

    # DELETE ALL confirmation opens from Settings
    $caBtn = Ensure-UiaVisible $root "Clear all data"
    Check ($null -ne $caBtn) "Clear all data button on Settings"
    if ($caBtn) {
        Click-El $caBtn "Clear all data"
        $dlg = Wait-WindowLike "Clear all data" 15
        $dlgText = ""
        if ($dlg) {
            $all = $dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($e in $all) { $dlgText += " " + $e.Current.Name }
        }
        Check ($dlgText -match "DELETE ALL") "DELETE ALL confirmation shown"
        if ($dlg) {
            $cancel = Find-El $dlg "Cancel" $CT::Button
            if ($cancel) { Click-El $cancel "dialog Cancel" } else { Send-Escape }
            Start-Sleep -Milliseconds 600
        }
    }

    # Back up now -> backed-up state
    $bbn = Ensure-UiaVisible $root "BtnBackupNow"
    if ($bbn) { Click-El $bbn "Back up now" }
    $backed = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        $hl = Find-ByAidAny $root "TxtBackupHeadline"
        if ($hl -and $hl.Current.Name -match "backed up") { $backed = $true; break }
    }
    Check $backed "backup state: backed up after Back up now"
    $det = Find-ByAidAny $root "TxtBackupDetail"
    Info "backup detail: $($det.Current.Name)"

    # --- age the backup -> old state (needs restart so settings.json reloads) ---
    Stop-App
    $bakDir = Join-Path $dataDir "backups"
    $newest = Get-ChildItem $bakDir -Recurse -Filter *.idbackup -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($newest) { $newest.LastWriteTime = (Get-Date).AddDays(-20) }
    $settingsJson = Join-Path $dataDir "settings.json"
    if (Test-Path $settingsJson) {
        $j = Get-Content $settingsJson -Raw | ConvertFrom-Json
        $j.lastBackupAt = (Get-Date).AddDays(-20).ToString("o")
        $j | ConvertTo-Json -Depth 5 | Set-Content $settingsJson -NoNewline
    }

    # ================= launch S2: old backup state =================
    $proc = Start-App $dataDir
    Resize-Client $proc $w $h
    [void](Go-Settings)
    $root = $AE::FromHandle($proc.MainWindowHandle)
    $hl = Ensure-UiaVisible $root "TxtBackupHeadline"
    Check ((Element-Text $hl) -match "No backup for") "backup state: old ('$($hl.Current.Name)')"

    # fresh backup again -> green for the final screenshot
    $bbn = Ensure-UiaVisible $root "BtnBackupNow"
    if ($bbn) { Click-El $bbn "Back up now" }
    $green = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        $hl = Find-ByAidAny $root "TxtBackupHeadline"
        if ($hl -and $hl.Current.Name -match "backed up") { $green = $true; break }
    }
    Check $green "backup state: backed up again"

    Save-Shot $proc "settings-final-${w}x${h}.png"
    Stop-App
}
# ---------- main ----------
switch ($Size) {
    1280 { Run-Size 1280 800 "1280x800" }
    1000 { Run-Size 1000 700 "1000x700" }
    860  { Run-Size 860 620 "860x620" }
    default {
        Run-Size 1280 800 "1280x800"
        Run-Size 1000 700 "1000x700"
        Run-Size 860 620 "860x620"
    }
}
Write-Output ""
Write-Output "RESULT: $script:Pass passed, $script:Fail failed"
