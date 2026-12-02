# Records parity live verification (RECORDS_VISUAL_PARITY_PLAN).
# Drives the PUBLISHED IDForge.exe via UI Automation on a throwaway
# IDFORGE_DATA_DIR seeded with employees/issues/audit rows, then captures
# docs/redesign/shots/records-<item>-<size>.png at 1280x800 and 860x620.
# Never touches the live DB.
param(
    [string]$Exe = "F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe",
    [string]$Shots = "F:\Web Design\ID Card Tool\docs\redesign\shots",
    [string]$CardGen = "F:\Web Design\ID Card Tool\tools\CardGen\bin\Debug\net8.0\CardGen.dll",
    [int]$Size = 0    # 0 = both, else 1280 or 860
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
    public const uint LEFTDOWN = 0x02, LEFTUP = 0x04, WHEEL = 0x0800;
}
'@
Add-Type -AssemblyName System.Windows.Forms

$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]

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
function Wait-El($root, $name, $type, $tries = 20) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-El $root $name $type
        if ($el) { return $el }
        Start-Sleep -Milliseconds 500
    }
    return $null
}
function Wait-ByAid($root, $aid, $type, $tries = 20) {
    for ($i = 0; $i -lt $tries; $i++) {
        $el = Find-ByAid $root $aid $type
        if ($el) { return $el }
        Start-Sleep -Milliseconds 500
    }
    return $null
}
function Wait-WindowByName($name, $tries = 25) {
    for ($i = 0; $i -lt $tries; $i++) {
        $wins = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
        foreach ($w in $wins) {
            if ($w.Current.Name -eq $name) { return $w }
            $kids = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
            foreach ($k in $kids) { if ($k.Current.Name -eq $name) { return $k } }
        }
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
    # the first click on an inactive window only activates it (the click is
    # eaten); click the title bar once so the real click reaches the control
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
    $r = $el.Current.BoundingRectangle
    if ([double]::IsNaN($r.X) -or [double]::IsInfinity($r.X) -or $r.Width -lt 1) {
        Write-Output "WARN: $what has no on-screen rect"; return
    }
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    $procId = $el.Current.ProcessId
    $aproc = Get-Process -Id $procId -ErrorAction SilentlyContinue
    if ($aproc) { Activate-App $aproc }
    # raise the app topmost and confirm nothing else covers the click point
    for ($i = 0; $i -lt 12; $i++) {
        $proc = Get-Process -Id $procId -ErrorAction SilentlyContinue
        if ($proc -and $proc.MainWindowHandle) {
            [U32]::SetForegroundWindow($proc.MainWindowHandle) | Out-Null
            [LL]::SetWindowPos($proc.MainWindowHandle, [IntPtr](-1), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
        }
        Start-Sleep -Milliseconds 200
        $pt = New-Object W32POINT; $pt.X = $x; $pt.Y = $y
        $wh = [U32]::WindowFromPoint($pt)
        $wpid = 0; [U32]::GetWindowThreadProcessId($wh, [ref]$wpid) | Out-Null
        if ($wpid -eq $procId) { break }
        Write-Host ("  occl i={0} hwnd={1} pid={2}" -f $i,$wh,$wpid)
        if ($wh -ne [IntPtr]::Zero) {
            # stuck topmost overlay (e.g. LockScreenBackstopFrame): make it
            # click-through so hit-testing passes to the app underneath
            $ex = [U32]::GetWindowLong($wh, -20)
            if ($ex -ge 0) {
                [U32]::SetWindowLong($wh, -20, ($ex -bor 0x00080020)) | Out-Null
                [LL]::SetWindowPos($wh, [IntPtr]::Zero, 0,0,0,0, 0x0020 -bor 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
            }
            [LL]::SetWindowPos($wh, [IntPtr](-2), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
        }
    }
    Start-Sleep -Milliseconds 150
    [U32]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 80
    [U32]::mouse_event([U32]::LEFTDOWN, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [U32]::mouse_event([U32]::LEFTUP, 0, 0, 0, [IntPtr]::Zero)
}
function Click-ElRaw($el, $what) {
    if (-not $el) { throw "element not found: $what" }
    $r = $el.Current.BoundingRectangle
    if ([double]::IsNaN($r.X) -or [double]::IsInfinity($r.X) -or $r.Width -lt 1) {
        Write-Output "WARN: $what has no on-screen rect"; return
    }
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    [U32]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 120
    [U32]::mouse_event([U32]::LEFTDOWN, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [U32]::mouse_event([U32]::LEFTUP, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 300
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
function Send-Keys($keys) { [System.Windows.Forms.SendKeys]::SendWait($keys) }
function Resize-Window($proc, $w, $h) {
    [LL]::SetWindowPos($proc.MainWindowHandle, [IntPtr]::Zero, 60, 40, $w, $h, 0x0040) | Out-Null
    Start-Sleep -Milliseconds 800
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
    catch {
        $g.Dispose(); $bmp.Dispose()
        Write-Output "WARN: CopyFromScreen failed for $file"
        return
    }
    $g.Dispose()
    [LL]::SetWindowPos($hwnd, [IntPtr](-2), 0,0,0,0, 0x0001 -bor 0x0002 -bor 0x0010) | Out-Null
    $out = Join-Path $Shots $file
    $bmp.Save($out); $bmp.Dispose()
    Write-Output "saved $out"
}
function Save-RectShot($rect, $file, $label) {
    if ($null -eq $rect -or $rect.Width -lt 10 -or $rect.Height -lt 10 -or
        [double]::IsNaN($rect.X) -or [double]::IsNaN($rect.Y) -or
        [double]::IsNaN($rect.Width) -or [double]::IsNaN($rect.Height) -or
        [double]::IsInfinity($rect.X) -or [double]::IsInfinity($rect.Y)) {
        Write-Output "WARN: bad rect for $file"; return
    }
    $w = [int]$rect.Width; $h = [int]$rect.Height
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen([int]$rect.X, [int]$rect.Y, 0, 0, $bmp.Size) }
    catch { $g.Dispose(); $bmp.Dispose(); Write-Output "WARN: rect shot failed $file"; return }
    $g.Dispose()
    $out = Join-Path $Shots $file
    $bmp.Save($out); $bmp.Dispose()
    Write-Output "saved $out ($label)"
}
function Shot-WindowEl($el, $file, $label) {
    if ($el -is [array]) { $el = $el | Select-Object -First 1 }
    if (-not $el) { Write-Output "WARN: no element for $file"; return }
    $r = $el.Current.BoundingRectangle
    if ($r -is [array]) { $r = $r | Select-Object -First 1 }
    # pad a little so the native title bar is included
    $px = $r.X - 4; $py = $r.Y - 4; $pw = $r.Width + 8; $ph = $r.Height + 8
    $padded = New-Object System.Windows.Rect($px, $py, $pw, $ph)
    Save-RectShot $padded $file $label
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
function Close-WindowEl($el, $what) {
    if (-not $el) { return }
    try {
        $wp = $el.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        if ($wp) { $wp.Close(); Start-Sleep -Milliseconds 800; return }
    } catch { }
    try {
        $phwnd = [IntPtr]$el.Current.NativeWindowHandle
        if ($phwnd -ne 0) { [U32]::SetForegroundWindow($phwnd) | Out-Null; Start-Sleep -Milliseconds 300 }
    } catch { }
    Send-Keys "{ESC}"
    Start-Sleep -Milliseconds 1000
}
function Client-Bottom($proc) {
    # screen-space bottom of the main window's client area
    $cr = New-Object RECT
    [LL]::GetClientRect($proc.MainWindowHandle, [ref]$cr) | Out-Null
    $pt = New-Object POINT
    [LL]::ClientToScreen($proc.MainWindowHandle, [ref]$pt) | Out-Null
    return $pt.Y + ($cr.Bottom - $cr.Top)
}
function Ensure-Visible($proc, $root, $aid) {
    # pane action buttons can sit below the fold inside PageRecords; at 860x620
    # the page only scrolls via its scrollbar (nested scrollers swallow the
    # wheel), so drive UIA ScrollPattern / the vertical ScrollBar instead.
    $bot = Client-Bottom $proc
    $page = $null; $sbar = $null
    for ($i = 0; $i -lt 15; $i++) {
        $el = Find-ByAid $root $aid $CT::Button
        if (-not $el) { Start-Sleep -Milliseconds 400; continue }
        $r = $el.Current.BoundingRectangle
        if ($r -is [array]) { $r = $r | Select-Object -First 1 }
        $cy = $r.Y + $r.Height / 2
        if (-not [double]::IsNaN($r.Y) -and $cy -lt $bot - 4 -and -not $el.Current.IsOffscreen) { return $el }
        if (-not $page) {
            $page = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, "PageRecords")))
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
            if (-not $scrolled -and -not $sbar) {
                # rightmost scrollbar under PageRecords = the page's own bar
                # (the detail pane has its own inner one further left)
                $bars = $page.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                    (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ScrollBar)))
                $bestX = -1.0
                foreach ($b in $bars) {
                    $br = $b.Current.BoundingRectangle
                    if ($br -is [array]) { $br = $br | Select-Object -First 1 }
                    if ($br.X -gt $bestX) { $bestX = $br.X; $sbar = $b }
                }
            }
            if (-not $scrolled -and $sbar) {
                try {
                    $rv = $sbar.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
                    if ($rv -and $rv.Current.Value -lt ($rv.Current.Maximum - 1)) {
                        $rv.SetValue([math]::Min($rv.Current.Maximum, $rv.Current.Value + 40))
                        $scrolled = $true
                    }
                } catch { }
            }
        }
        if (-not $scrolled) { Wheel-Down 700 400 2 }
        Start-Sleep -Milliseconds 400
    }
    return Find-ByAid $root $aid $CT::Button
}
function Select-FirstRow($root) {
    $dgEl = Find-ByAid $root "LstRecords" $CT::DataGrid
    if (-not $dgEl) { return }
    # prefer UIA selection (no mouse needed); fall back to a real click on row 1
    $item = $dgEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::DataItem)))
    if (-not $item) {
        $item = $dgEl.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Custom)))
    }
    $clicked = $false
    if ($item) {
        try {
            $si = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            if ($si) { $si.Select(); $clicked = $true }
        } catch { }
        if (-not $clicked) {
            try { Click-El $item "first row"; $clicked = $true } catch { }
        }
    }
    if (-not $clicked) {
        $gr = $dgEl.Current.BoundingRectangle
        if ($gr -is [array]) { $gr = $gr | Select-Object -First 1 }
        [U32]::SetCursorPos([int]($gr.X + 200), [int]($gr.Y + 45)) | Out-Null
        Start-Sleep -Milliseconds 200
        [U32]::mouse_event([U32]::LEFTDOWN,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60
        [U32]::mouse_event([U32]::LEFTUP,0,0,0,[IntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 1200
    # verify a pane action got enabled; if not, retry with a real row click
    $en = Find-ByAid $root "BtnEditRec" $CT::Button
    if ($en -and -not $en.Current.IsEnabled -and $item) {
        try { Click-El $item "first row (retry)" } catch { }
        Start-Sleep -Milliseconds 1000
    }
}
function Stop-App { Get-Process IDForge -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
function Wheel-Down($x, $y, $notches) {
    [U32]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 200
    for ($i = 0; $i -lt $notches; $i++) {
        [U32]::mouse_event([U32]::WHEEL, 0, 0, -120, [IntPtr]::Zero)
        Start-Sleep -Milliseconds 150
    }
    Start-Sleep -Milliseconds 500
}

# ---------- seed ----------
function Seed-Db([string]$dir) {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    New-Item -ItemType Directory -Force $dir | Out-Null
    $proc = Start-App $dir
    Stop-App
    $db = Join-Path $dir "idcard.db"
    for ($i = 0; $i -lt 30 -and -not (Test-Path $db); $i++) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Path $db)) { throw "temp idcard.db not created" }
    Start-Sleep -Seconds 1

    $py = @"
import sqlite3, datetime, calendar
today = datetime.date.today()
def d(s): return datetime.date.fromisoformat(s)
def addm(dt, months):
    m = dt.month - 1 + months
    y = dt.year + m // 12
    m = m % 12 + 1
    day = min(dt.day, calendar.monthrange(y, m)[1])
    return datetime.date(y, m, day)
now = datetime.datetime.utcnow().isoformat() + "Z"
conn = sqlite3.connect(r"$($db -replace '\\','/')")
c = conn.cursor()
emps = [
    # (uid, name, blood, pos, contract)
    ("810000001", "Asha Rahman",   "O+",  "Card Technician",   "Permanent"),
    ("810000002", "Karim Uddin",   "B+",  "Junior Executive", "Contractual"),
    ("810000003", "Fatema Khan",   "A-",  "Senior Developer",  "Permanent"),
    ("810000004", "Jamal Sheikh",  "O-",  "Intern",            "Contractual"),
    ("810000005", "Nabila Akter",  "AB+", "Team Lead",         "Permanent"),
    ("810000006", "Sharmeen Akter", "B-", "Accountant",        "Permanent"),
    ("810000007", "Rafiq Hasan",   "A+",  "Driver",            "Contractual"),
]
ids = {}
for uid, name, blood, pos, ct in emps:
    cur = c.execute("INSERT INTO Employees (Uid,Name,BloodGroup,Position,ContractType,CreatedAt) VALUES (?,?,?,?,?,?)",
                    (uid, name, blood, pos, ct, now))
    ids[name] = cur.lastrowid

def issue(emp, ver, printd, vu, issued=None):
    c.execute("""INSERT INTO CardIssues (EmployeeId,Version,PrintDate,ValidUntil,IssuedAt,IssueKey)
                 VALUES (?,?,?,?,?,?)""",
              (ids[emp], ver, printd.isoformat(), vu.isoformat(),
               (issued or printd).isoformat() + "T09:00:00+06:00", f"shot-{emp}-{ver}"))
    return c.execute("SELECT MAX(Id) FROM CardIssues").fetchone()[0]

# Asha: v1 expired -> reprint; v2 active (re-issue 30 days ago)
issue("Asha Rahman", 1, today - datetime.timedelta(days=400), addm(today - datetime.timedelta(days=400), 12))
issue("Asha Rahman", 2, today - datetime.timedelta(days=30),  addm(today - datetime.timedelta(days=30), 12))
issue("Karim Uddin", 1, today - datetime.timedelta(days=170), addm(today - datetime.timedelta(days=170), 6))
issue("Fatema Khan", 1, today - datetime.timedelta(days=400), addm(today - datetime.timedelta(days=400), 12))
issue("Jamal Sheikh",1, today - datetime.timedelta(days=60),  addm(today - datetime.timedelta(days=60), 6))
issue("Nabila Akter",1, today - datetime.timedelta(days=100), addm(today - datetime.timedelta(days=100), 12))
# Sharmeen: Permanent valid until the last day of this month (expire this month)
last = datetime.date(today.year, today.month, calendar.monthrange(today.year, today.month)[1])
issue("Sharmeen Akter", 1, addm(last, -12), last)
# Rafiq: no issue -> "-" pill / no card image

aid = ids["Asha Rahman"]
audit = [
    ("issue",    "Issued v1, valid until " + addm(today - datetime.timedelta(days=400), 12).strftime("%d/%m/%Y")),
    ("reprint",  "Reprinted v1 to UID810000001_v1.png"),
    ("edit",     "Edited record (position)"),
    ("reissue",  "Issued v2, valid until " + addm(today - datetime.timedelta(days=30), 12).strftime("%d/%m/%Y")),
    ("save-as",  "Saved v2 as UID810000001_v2.png"),
]
base = datetime.datetime.utcnow() - datetime.timedelta(days=60)
for i, (action, detail) in enumerate(audit):
    at = (base + datetime.timedelta(days=i)).isoformat() + "Z"
    c.execute("INSERT INTO AuditLog (EmployeeId,Action,Detail,User,At) VALUES (?,?,?,?,?)",
              (aid, action, detail, "shot", at))
conn.commit(); conn.close()
print("seeded")
"@
    $tmp = [IO.Path]::GetTempFileName() + ".py"
    [IO.File]::WriteAllText($tmp, $py)
    python $tmp
    Remove-Item $tmp

    # Render real card PNG+PDF for every issued card and record outputs.
    $outDir = Join-Path $dir "output"
    & $dotnetExe $CardGen $db $outDir
    if ($LASTEXITCODE -ne 0) { throw "CardGen failed ($LASTEXITCODE)" }
}

# ---------- per-size capture ----------
function Shot-Records([int]$w, [int]$h, [string]$tag, [string]$dataDir) {
    $proc = Start-App $dataDir
    Resize-Window $proc $w $h
    Start-Sleep -Seconds 2
    $root = Root-El $proc

    # Records page — real click on the nav radio (SelectionItemPattern.Select
    # does not fire Checked; SendKeys needs foreground the script can't
    # reliably guarantee). Click-El focuses the window first.
    $nav = Wait-ByAid $root "NavRecords" $CT::RadioButton 20
    if (-not $nav) { throw "NavRecords not found" }
    $grid = $null
    for ($try = 0; $try -lt 4 -and -not $grid; $try++) {
        $nr = $nav.Current.BoundingRectangle
        Write-Host ("nav rect: {0},{1} {2}x{3}  hwnd={4}" -f [int]$nr.X,[int]$nr.Y,[int]$nr.Width,[int]$nr.Height, $proc.MainWindowHandle)
        Click-El $nav "Records nav"
        Start-Sleep -Milliseconds 1500
        $grid = Find-ByAid $root "LstRecords" $CT::DataGrid
        if (-not $grid) { $nav = Find-ByAid $root "NavRecords" $CT::RadioButton; if (-not $nav) { break } }
    }
    if (-not $grid) { throw "LstRecords not found" }

    # 1. list page: header, search, filters, grid, detail pane, status bar
    Save-Shot $proc "records-list-$tag.png"

    # 2. Data tools menu open (must NOT contain Clear all data)
    $tools = Find-ByAid $root "BtnDataTools" $CT::Button
    if ($tools) {
        Invoke-El $tools "Data tools"
        Start-Sleep -Milliseconds 900
        $gr = $tools.Current.BoundingRectangle
        if ($gr -is [array]) { $gr = $gr | Select-Object -First 1 }
        # popup opens below the button ~ MinWidth 240, items ~ 5 rows
        $menuBottom = $gr.Bottom - 2
        $menuRect = New-Object System.Windows.Rect($gr.X, $menuBottom, 260, 300)
        Save-RectShot $menuRect "records-data-tools-$tag.png" "menu"
        # sanity: menu items present, no Clear all data
        $menuItems = @()
        foreach ($aid in @("BtnMenuExportCsv","BtnMenuExportJson","BtnMenuBackupNow","BtnMenuRestore","BtnMenuDeletedRecords")) {
            $mi = $AE::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.AndCondition(
                    (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $aid)),
                    (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)))))
            if ($mi) { $menuItems += $mi }
        }
        Write-Output ("  data-tools items found: " + $menuItems.Count)
        Send-Keys "{ESC}"
        Start-Sleep -Milliseconds 500
    } else { Write-Output "WARN: Data tools button not found" }

    # filter to the demo employee (real click also dismisses any open popup)
    $search = Wait-ByAid $root "TxtSearch" $CT::Edit 10
    if ($search) {
        try { Click-El $search "search box" } catch { }
        Start-Sleep -Milliseconds 300
        Set-Text $search "Asha"; Start-Sleep -Milliseconds 900
    }

    # select first grid row -> detail pane
    Select-FirstRow $root
    Save-Shot $proc "records-detail-$tag.png"

    # 3. Edit (details only) dialog
    $editBtn = Ensure-Visible $proc $root "BtnEditRec"
    if ($editBtn) {
        Click-El $editBtn "Edit"
        $dlg = Wait-WindowByName "Edit record" 15
        if (-not $dlg) {
            try { Invoke-El $editBtn "Edit (retry)" } catch { }
            $dlg = Wait-WindowByName "Edit record" 10
        }
        if ($dlg) {
            Shot-WindowEl $dlg "records-edit-details-$tag.png" "dialog"
            $cancel = Find-El $dlg "Cancel" $CT::Button
            if ($cancel) { try { Invoke-El $cancel "cancel" } catch { Click-El $cancel "cancel" } }
            Start-Sleep -Milliseconds 600
        } else { Write-Output "WARN: Edit record dialog not found" }
    } else { Write-Output "WARN: Edit button not found" }

    # 4. Edit photo and card... -> New card popup; expiry radios inside
    $epc = Ensure-Visible $proc $root "BtnEditPhotoCard"
    if ($epc) {
        Click-El $epc "Edit photo and card"
        $pop = Wait-WindowByName "Edit photo and card — Asha Rahman" 20
        if (-not $pop) {
            # click may have missed — retry via Invoke pattern
            $epc2 = Ensure-Visible $proc $root "BtnEditPhotoCard"
            if ($epc2) { try { Invoke-El $epc2 "Edit photo and card (retry)" } catch { } }
            $pop = Wait-WindowByName "Edit photo and card — Asha Rahman" 10
            if (-not $pop) { $pop = Wait-WindowByName "Edit photo and card - Asha Rahman" 5 }
        }
        if ($pop) {
            Start-Sleep -Milliseconds 1200
            Shot-WindowEl $pop "records-edit-photo-card-$tag.png" "popup"
            # Contractual -> 6 months
            $rc = Find-ByAid $pop "RadContractContract" $CT::RadioButton
            if ($rc) { try { Invoke-El $rc "contractual" } catch { Click-El $rc "contractual" }; Start-Sleep -Milliseconds 800 }
            Shot-WindowEl $pop "records-expiry-6mo-$tag.png" "popup-contractual"
            # Permanent -> 12 months
            $rp = Find-ByAid $pop "RadContractPerm" $CT::RadioButton
            if ($rp) { try { Invoke-El $rp "permanent" } catch { Click-El $rp "permanent" }; Start-Sleep -Milliseconds 800 }
            Shot-WindowEl $pop "records-expiry-1yr-$tag.png" "popup-permanent"
            # close popup
            Close-WindowEl $pop "edit popup"
        } else { Write-Output "WARN: edit-card popup not found" }
    } else { Write-Output "WARN: Edit photo and card button not found" }

    # 5. Re-issue... -> popup with print date = today
    Select-FirstRow $root
    $reBtn = Ensure-Visible $proc $root "BtnReissue"
    if ($reBtn) {
        Click-El $reBtn "Re-issue"
        $pop2 = Wait-WindowByName "Re-issue Asha Rahman's card" 15
        if (-not $pop2) {
            $reBtn2 = Ensure-Visible $proc $root "BtnReissue"
            if ($reBtn2) { try { Invoke-El $reBtn2 "Re-issue (retry)" } catch { } }
            $pop2 = Wait-WindowByName "Re-issue Asha Rahman's card" 10
        }
        if ($pop2) {
            Start-Sleep -Milliseconds 1200
            Shot-WindowEl $pop2 "records-reissue-$tag.png" "popup"
            Close-WindowEl $pop2 "re-issue popup"
        } else { Write-Output "WARN: re-issue popup not found" }
    } else { Write-Output "WARN: Re-issue button not found" }

    # 6. Reprint -> Save As dialog -> confirm path -> result dialog shot
    Select-FirstRow $root
    $rpBtn = Ensure-Visible $proc $root "BtnReprint"
    if ($rpBtn) {
        Click-El $rpBtn "Reprint"
        $saveDlg = $null
        for ($round = 0; $round -lt 2 -and -not $saveDlg; $round++) {
        if ($round -gt 0) {
            $rpBtn = Ensure-Visible $proc $root "BtnReprint"
            if ($rpBtn) { try { Invoke-El $rpBtn "Reprint (retry)" } catch { } }
        }
        for ($i = 0; $i -lt 25 -and -not $saveDlg; $i++) {
            # the common file dialog shows up as a descendant Window of the owner
            $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
            foreach ($ww in $wins) {
                $nm = $ww.Current.Name
                if ($nm -and $nm -match "Save card|Save As|Save Attachment") { $saveDlg = $ww; break }
            }
            if (-not $saveDlg) {
                $tops = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.Condition]::TrueCondition)
                foreach ($ww in $tops) {
                    $nm = $ww.Current.Name
                    if ($nm -and $nm -match "Save card|Save As|Save Attachment") { $saveDlg = $ww; break }
                }
            }
            if (-not $saveDlg) { Start-Sleep -Milliseconds 400 }
        }
        }
        if ($saveDlg) {
            # filename field is an editable ComboBox in the common file dialog
            $nameEdit = $null
            $cands = $saveDlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                (New-Object System.Windows.Automation.OrCondition(
                    (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ComboBox)),
                    (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))))
            foreach ($c in $cands) {
                $cn = $c.Current.Name
                if ($cn -match "File name|File name:") { $nameEdit = $c; break }
            }
            if (-not $nameEdit) {
                foreach ($c in $cands) {
                    if (-not $c.Current.IsReadOnly) { $nameEdit = $c; break }
                }
            }
            if (-not $nameEdit -and $cands.Count -gt 0) { $nameEdit = $cands[0] }
            $target = Join-Path $env:TEMP "idforge-reprint-shot.png"
            if ($nameEdit) {
                # the common dialog's filename box is a ComboBox whose editable
                # part is a child Edit — set that when present
                $editTarget = $nameEdit
                if ($nameEdit.Current.ControlType -eq $CT::ComboBox) {
                    $inner = $nameEdit.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))
                    if ($inner) { $editTarget = $inner }
                }
                try { Set-Text $editTarget $target; Start-Sleep -Milliseconds 400 }
                catch {
                    # fallback: click the field and type the path
                    try { Click-El $nameEdit "filename" } catch { }
                    Start-Sleep -Milliseconds 300
                    [System.Windows.Forms.SendKeys]::SendWait($target)
                    Start-Sleep -Milliseconds 400
                }
            }
            $saveBtn = Find-El $saveDlg "Save" $CT::Button
            if (-not $saveBtn) { $saveBtn = Find-El $saveDlg "Save" $CT::SplitButton }
            if ($saveBtn) { Invoke-El $saveBtn "Save" } else { Send-Keys "%s" }
            Start-Sleep -Milliseconds 2500
            $info = Wait-WindowByName "Reprint" 15
            if (-not $info) { $info = Wait-WindowLike "reprint|Reprinted|Card reprinted" 10 }
            if ($info) {
                Shot-WindowEl $info "records-reprint-$tag.png" "dialog"
                $ok = Find-El $info "Close" $CT::Button
                if (-not $ok) { $ok = Find-El $info "OK" $CT::Button }
                if ($ok) { try { Invoke-El $ok "close" } catch { Click-El $ok "close" } }
                Start-Sleep -Milliseconds 600
            } else { Write-Output "WARN: reprint result dialog not found" }
        } else { Write-Output "WARN: Save As dialog not found" }
    } else { Write-Output "WARN: Reprint button not found" }

    # re-select row so the detail pane shows the refreshed history
    Start-Sleep -Milliseconds 800
    Select-FirstRow $root

    # 7. history pane: scroll the detail pane down to show timeline entries
    $paneRect = $null
    $pane = Find-ByAid $root "PnlRecDetail" $CT::Custom
    if (-not $pane) { $pane = Find-ByAid $root "PnlRecDetail" $CT::Pane }
    if (-not $pane) { $pane = Find-ByAid $root "PnlRecDetail" $CT::Group } 
    if ($pane) { $paneRect = $pane.Current.BoundingRectangle }
    if ($paneRect -is [array]) { $paneRect = $paneRect | Select-Object -First 1 }
    if (-not $paneRect -or $paneRect.Width -lt 10) {
        # fallback: right edge of window
        $wr = $proc.MainWindowHandle
        $paneX = $gr2.Right + 40; $paneY = $gr2.Y + 120
        $paneRect = New-Object System.Windows.Rect($paneX, $paneY, 300, 400)
    }
    Wheel-Down ([int]($paneRect.X + $paneRect.Width/2)) ([int]($paneRect.Y + $paneRect.Height/2)) 6
    Save-Shot $proc "records-history-$tag.png"

    # 8. Delete... -> confirm -> Deleted records window
    Select-FirstRow $root
    $delBtn = Ensure-Visible $proc $root "BtnDeleteRec"
    if ($delBtn) {
        Click-El $delBtn "Delete"
        $confirm = Wait-WindowByName "Delete record" 15
        if (-not $confirm) {
            try { Invoke-El $delBtn "Delete (retry)" } catch { }
            $confirm = Wait-WindowByName "Delete record" 10
        }
        if ($confirm) {
            Start-Sleep -Milliseconds 800
            Shot-WindowEl $confirm "records-delete-record-$tag.png" "dialog"
            $delOk = Find-El $confirm "Delete" $CT::Button
            # the destructive confirm button text is "Delete"
            if ($delOk) { Invoke-El $delOk "confirm delete" } else {
                $delOk = Find-El $confirm "Yes" $CT::Button
                if ($delOk) { Invoke-El $delOk "confirm delete" }
            }
            Start-Sleep -Milliseconds 1200
        } else { Write-Output "WARN: delete confirm dialog not found" }
    } else { Write-Output "WARN: Delete button not found" }

    # Data tools -> Deleted records
    $tools2 = Find-ByAid $root "BtnDataTools" $CT::Button
    if ($tools2) {
        Invoke-El $tools2 "Data tools"
        Start-Sleep -Milliseconds 800
        $delItem = $AE::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.AndCondition(
                (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, "BtnMenuDeletedRecords")),
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)))))
        if ($delItem) {
            Click-ElRaw $delItem "Deleted records menu item"
            $delWin = Wait-WindowByName "Deleted records" 15
            if ($delWin) {
                Start-Sleep -Milliseconds 1200
                Shot-WindowEl $delWin "records-deleted-$tag.png" "window"
                $closeBtn = Find-El $delWin "Close" $CT::Button
                if ($closeBtn) { try { Invoke-El $closeBtn "close" } catch { Click-El $closeBtn "close" } }
                Start-Sleep -Milliseconds 600
            } else { Write-Output "WARN: Deleted records window not found" }
        } else { Write-Output "WARN: Deleted records menu item not found"; Send-Keys "{ESC}" }
    } else { Write-Output "WARN: Data tools button not found (2nd)" }

    Save-Shot $proc "records-final-$tag.png"
    Stop-App
}

try {
    $sizes = @()
    if ($Size -eq 0) { $sizes = @(@{w=1280;h=800;t="1280x800"}, @{w=860;h=620;t="860x620"}) }
    elseif ($Size -eq 1280) { $sizes = @(@{w=1280;h=800;t="1280x800"}) }
    else { $sizes = @(@{w=860;h=620;t="860x620"}) }

    $dataDir = Join-Path $env:TEMP ("idforge-rec-shots-" + [guid]::NewGuid().ToString("N").Substring(0,8))
    $dotnetExe = "$env:USERPROFILE\.dotnet\dotnet.exe"
    if (-not (Test-Path $dotnetExe)) { $dotnetExe = (Get-Command dotnet).Source }
    Seed-Db $dataDir
    foreach ($s in $sizes) { Shot-Records $s.w $s.h $s.t $dataDir }
} finally {
    Stop-App
    Write-Output "done. data dir kept at $dataDir"
}
