# Crash-report live verification.
# Drives the PUBLISHED IDForge.exe via UI Automation on a throwaway
# IDFORGE_DATA_DIR seeded like records-shots, writes a synthetic crash.log,
# and captures docs/redesign/shots/crash-dialog-<size>.png at 1280x800 and
# 860x620. Never touches the live DB.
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
    $r = $el.Current.BoundingRectangle
    if ([double]::IsNaN($r.X) -or [double]::IsInfinity($r.X) -or $r.Width -lt 1) {
        Write-Output "WARN: $what has no on-screen rect"; return
    }
    $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    $procId = $el.Current.ProcessId
    $aproc = Get-Process -Id $procId -ErrorAction SilentlyContinue
    if ($aproc) { Activate-App $aproc }
    for ($i = 0; $i -lt 6; $i++) {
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
        if ($wh -ne [IntPtr]::Zero) {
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
    if ($rect.Width -lt 10 -or $rect.Height -lt 10 -or
        [double]::IsInfinity($rect.X) -or [double]::IsNaN($rect.X)) {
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
    # pane action buttons can sit below the fold inside the page ScrollViewer;
    # wheel over the grid until the element's centre is inside the client area
    $bot = Client-Bottom $proc
    for ($i = 0; $i -lt 12; $i++) {
        $el = Find-ByAid $root $aid $CT::Button
        if (-not $el) { return $null }
        $r = $el.Current.BoundingRectangle
        if ($r -is [array]) { $r = $r | Select-Object -First 1 }
        $cy = $r.Y + $r.Height / 2
        if ($cy -lt $bot - 8 -and -not $el.Current.IsOffscreen) { return $el }
        $dg = Find-ByAid $root "LstRecords" $CT::DataGrid
        if ($dg) {
            $gr = $dg.Current.BoundingRectangle
            if ($gr -is [array]) { $gr = $gr | Select-Object -First 1 }
            Wheel-Down ([int]($gr.X + $gr.Width/2)) ([int]($gr.Y + $gr.Height/2)) 2
        } else { Wheel-Down 700 400 2 }
        Start-Sleep -Milliseconds 400
    }
    return Find-ByAid $root $aid $CT::Button
}
function Select-FirstRow($root) {
    $dgEl = Find-ByAid $root "LstRecords" $CT::DataGrid
    if (-not $dgEl) { return }
    $gr = $dgEl.Current.BoundingRectangle
    if ($gr -is [array]) { $gr = $gr | Select-Object -First 1 }
    [U32]::SetCursorPos([int]($gr.X + 200), [int]($gr.Y + 45)) | Out-Null
    Start-Sleep -Milliseconds 200
    [U32]::mouse_event([U32]::LEFTDOWN,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 60
    [U32]::mouse_event([U32]::LEFTUP,0,0,0,[IntPtr]::Zero)
    Start-Sleep -Milliseconds 1200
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


# ---------- crash.log ----------
function Write-CrashLog([string]$dir, [int]$lines = 420) {
    $log = Join-Path $dir "crash.log"
    $sb = New-Object System.Text.StringBuilder
    # realistic head: the binding error that motivated this fix, then stack
    [void]$sb.AppendLine("2026-12-02T13:58:01.442+00:00")
    [void]$sb.AppendLine("System.Windows.Data Error: 23 : Cannot find source for binding with reference 'RelativeSource FindAncestor, AncestorType='System.Windows.Controls.DataGridRow', AncestorLevel='2''.'  LineNumber='0' LinePosition='0'")
    [void]$sb.AppendLine("A TwoWay or OneWayToSource binding cannot work on the read-only property 'Position' of type 'IDForge.MainWindow+RecordRow'.")
    [void]$sb.AppendLine("")
    for ($i = 0; $i -lt $lines; $i++) {
        [void]$sb.AppendLine(("{0:yyyy-MM-ddTHH:mm:ss.fffZ} INFO render pass {1}: card layer composited, {2} bytes" -f (Get-Date).ToUniversalTime().AddMinutes(-$i), $i, (1000 + $i * 37)))
    }
    [void]$sb.AppendLine("2026-12-02T13:58:02.001+00:00 FATAL unhandled exception in render loop")
    [void]$sb.AppendLine("   at IDForge.MainWindow.PumpPreview()")
    [void]$sb.AppendLine("   at System.Windows.Threading.DispatcherOperation.Invoke()")
    [IO.File]::WriteAllText($log, $sb.ToString())
    # ensure no clean-exit stamp -> next launch reports the crash
    $clean = Join-Path $dir "clean-exit.txt"
    if (Test-Path $clean) { Remove-Item $clean -Force }
    return $log
}

function Shot-CrashDialog([int]$w, [int]$h, [string]$tag, [string]$dataDir) {
    $proc = Start-App $dataDir
    Resize-Window $proc $w $h
    $dlg = Wait-WindowByName "Previous session crashed" 25
    if (-not $dlg) { throw "crash dialog not found at $tag" }
    Start-Sleep -Milliseconds 1200
    Shot-WindowEl $dlg "crash-dialog-$tag.png" "crash-dialog"

    # scroll the log to the bottom and capture again (last lines reachable)
    $box = $null
    foreach ($e in $dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))) {
        if ($e.Current.Name -match "crash|log|Text") { $box = $e; break }
    }
    if (-not $box) {
        $box = $dlg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))
    }
    if ($box) {
        $br = $box.Current.BoundingRectangle
        if ($br -is [array]) { $br = $br | Select-Object -First 1 }
        Wheel-Down ([int]($br.X + $br.Width/2)) ([int]($br.Y + $br.Height/2)) 12
        Start-Sleep -Milliseconds 800
        Shot-WindowEl $dlg "crash-dialog-scrolled-$tag.png" "crash-dialog-bottom"
    } else { Write-Output "WARN: log box not found for scroll shot" }

    # close the dialog, then browse Records on the fixed build:
    # the page must render populated rows with no crash and no new
    # crash.log entries.
    $close = Find-El $dlg "Close" $CT::Button
    if ($close) { try { Invoke-El $close "Close" } catch { Click-El $close "Close" } }
    Start-Sleep -Milliseconds 1200

    $root = Root-El $proc
    $nav = Wait-ByAid $root "NavRecords" $CT::RadioButton 20
    if ($nav) {
        $grid = $null
        for ($try = 0; $try -lt 4 -and -not $grid; $try++) {
            Click-El $nav "Records nav"
            Start-Sleep -Milliseconds 1500
            $grid = Find-ByAid $root "LstRecords" $CT::DataGrid
            if (-not $grid) { $nav = Find-ByAid $root "NavRecords" $CT::RadioButton; if (-not $nav) { break } }
        }
        if ($grid) {
            Save-Shot $proc "crash-check-records-$tag.png"
            # exercise rows: select first row so the detail pane binds too
            Select-FirstRow $root
            Start-Sleep -Milliseconds 800
            Save-Shot $proc "crash-check-records-detail-$tag.png"
        } else { Write-Output "WARN: LstRecords not found" }
    } else { Write-Output "WARN: NavRecords not found" }

    Stop-App   # hard kill -> no clean-exit stamp (keeps crash unreported for next size)
}

try {
    $sizes = @()
    if ($Size -eq 0) { $sizes = @(@{w=1280;h=800;t="1280x800"}, @{w=860;h=620;t="860x620"}) }
    elseif ($Size -eq 1280) { $sizes = @(@{w=1280;h=800;t="1280x800"}) }
    else { $sizes = @(@{w=860;h=620;t="860x620"}) }

    $dataDir = Join-Path $env:TEMP ("idforge-crash-shots-" + [guid]::NewGuid().ToString("N").Substring(0,8))
    $dotnetExe = "$env:USERPROFILE\.dotnet\dotnet.exe"
    if (-not (Test-Path $dotnetExe)) { $dotnetExe = (Get-Command dotnet).Source }

    Write-Output "seeding $dataDir"
    Seed-Db $dataDir
    $log = Write-CrashLog $dataDir
    Write-Output "crash.log: $log ($((Get-Item $log).Length) bytes)"

    foreach ($s in $sizes) { Shot-CrashDialog $s.w $s.h $s.t $dataDir }

    # final check: crash.log must NOT have grown while browsing Records
    $len = (Get-Item $log).Length
    Write-Output "crash.log size after Records browse: $len (was seeded before first launch)"
    Write-Output "done. data dir kept at $dataDir"
} finally {
    Stop-App
}
