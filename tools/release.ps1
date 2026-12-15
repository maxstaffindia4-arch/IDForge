#requires -Version 5.1
<#
.SYNOPSIS
    Build the IDForge installer and (optionally) publish a GitHub release.

.DESCRIPTION
    Repeatable release pipeline. Every step is guarded so a bad build can
    never reach users:

      1. Cleans publish\idforge first - dotnet publish does NOT remove stale
         files, and leftover hostfxr.dll/coreclr.dll from older builds get
         packaged and hijack framework resolution at runtime.
      2. Publishes self-contained win-x64 (same command as tools\review.ps1).
      3. Verifies the output is REALLY self-contained:
           - IDForge.runtimeconfig.json must contain "includedFrameworks"
           - coreclr.dll and hostfxr.dll must exist next to IDForge.exe
         A framework-dependent build shows "You must install or update .NET"
         on launch and is rejected here.
      4. Compiles installer\idforge.iss with ISCC (Inno Setup 6 or 7).
      5. Sanity-checks the setup exe size (default 150-400 MB; a correct
         self-contained build is ~241 MB - anything far off means the
         payload is wrong).
      6. With -Publish, creates or updates the GitHub release for tag vX.Y.Z
         (version read from IDForge.csproj) and uploads the setup exe,
         replacing any existing asset of the same name.

.EXAMPLE
    tools\release.ps1                 # build + verify installer only
    tools\release.ps1 -Publish        # build, verify, create GitHub release
#>
param(
    [string]$Configuration = "Release",
    [switch]$Publish,
    [string]$Repo = "maxstaffindia4-arch/IDForge",
    [double]$MinSizeMB = 150,
    [double]$MaxSizeMB = 400
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Fail([string]$msg) { Write-Host "RELEASE FAILED: $msg" -ForegroundColor Red; exit 1 }
function Info([string]$msg) { Write-Host $msg -ForegroundColor Cyan }

# --- dotnet (prefer the user-profile SDK, same as review.ps1) ---------------
$dotnetExe = "$env:USERPROFILE\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) {
    $dotnetExe = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
}
if (-not $dotnetExe -or -not (Test-Path $dotnetExe)) { Fail "dotnet SDK not found" }

# --- version from csproj ----------------------------------------------------
[xml]$csproj = Get-Content "src\IDForge\IDForge.csproj"
$version = $csproj.Project.PropertyGroup.Version
if (-not $version) { Fail "Could not read <Version> from src\IDForge\IDForge.csproj" }
$tag = "v$version"
Info "IDForge $tag"

# --- 1. clean publish folder -------------------------------------------------
$pubDir = Join-Path $root "publish\idforge"
if (Test-Path $pubDir) {
    Info "Cleaning $pubDir"
    Remove-Item $pubDir -Recurse -Force
}

# --- 2. publish self-contained win-x64 ---------------------------------------
Info "Publishing self-contained win-x64..."
& $dotnetExe publish src\IDForge -c $Configuration -r win-x64 --self-contained true -o publish\idforge
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed (exit $LASTEXITCODE)" }

# --- 3. verify self-contained -------------------------------------------------
$runtimeConfig = Join-Path $pubDir "IDForge.runtimeconfig.json"
if (-not (Test-Path $runtimeConfig)) { Fail "IDForge.runtimeconfig.json missing from publish output" }
$rc = Get-Content $runtimeConfig -Raw
if ($rc -notmatch '"includedFrameworks"') {
    Fail "Publish is framework-dependent (runtimeconfig has no includedFrameworks). Refusing to package - the app would demand .NET at launch."
}
foreach ($f in @("coreclr.dll", "hostfxr.dll", "IDForge.exe")) {
    if (-not (Test-Path (Join-Path $pubDir $f))) { Fail "$f missing from publish output" }
}
Info "Self-contained verified (includedFrameworks + coreclr/hostfxr present)"

# --- 3b. no user data in the payload ------------------------------------------
# The app creates its database/photos/backups in %LOCALAPPDATA%\IDForge at
# runtime; none of it may ship inside the installer.
$dataPatterns = @("*.db", "*.db-wal", "*.db-shm", "*.db-journal")
$dataDirs = @("photos", "cards", "backups", "output")
$leaked = Get-ChildItem $pubDir -Recurse -File | Where-Object {
    $n = $_.Name.ToLowerInvariant()
    $hit = $false
    foreach ($p in $dataPatterns) { if ($n -like $p.ToLowerInvariant()) { $hit = $true; break } }
    if (-not $hit) {
        $rel = $_.FullName.Substring($pubDir.Length).TrimStart('\')
        $top = ($rel -split '\\')[0].ToLowerInvariant()
        if ($dataDirs -contains $top) { $hit = $true }
    }
    $hit
}
if ($leaked) {
    $names = ($leaked | Select-Object -First 10 | ForEach-Object { $_.FullName.Substring($root.Length).TrimStart('\') }) -join ", "
    Fail "User-data files found in publish output (must never ship): $names"
}
Info "No data files in publish output."

# --- 4. compile installer -----------------------------------------------------
$iscc = $null
foreach ($cand in @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe")) {
    if ($cand -and (Test-Path $cand)) { $iscc = $cand; break }
}
if (-not $iscc) { Fail "ISCC.exe not found - install Inno Setup 6 or 7" }

$setupExe = Join-Path $root "dist\IDForge-Setup-$version.exe"
Info "Compiling installer with $iscc ..."
& $iscc "installer\idforge.iss" | Out-Host
if ($LASTEXITCODE -ne 0) { Fail "ISCC failed (exit $LASTEXITCODE)" }
if (-not (Test-Path $setupExe)) { Fail "Expected output missing: $setupExe" }

# --- 5. size sanity check -------------------------------------------------------
$sizeMB = [math]::Round((Get-Item $setupExe).Length / 1MB, 1)
Info ("Installer: {0} ({1} MB)" -f $setupExe, $sizeMB)
if ($sizeMB -lt $MinSizeMB -or $sizeMB -gt $MaxSizeMB) {
    $msg = "Installer size {0} MB outside expected range {1}-{2} MB - payload is probably wrong. " +
           "Expected ~241 MB for a self-contained win-x64 build." -f $sizeMB, $MinSizeMB, $MaxSizeMB
    Fail $msg
}
Info "Size check passed."

if (-not $Publish) {
    Write-Host ""
    Write-Host "Installer ready: $setupExe" -ForegroundColor Green
    Write-Host "Re-run with -Publish to create/update the GitHub release." -ForegroundColor Green
    exit 0
}

# --- 6. GitHub release ---------------------------------------------------------
$cred = "protocol=https`nhost=github.com`n`n" | git credential fill
$token = ($cred | Where-Object { $_ -like "password=*" }) -replace "^password=", ""
if (-not $token) { Fail "No GitHub credential found (git credential fill)" }
$headers = @{ Authorization = "Bearer $token"; Accept = "application/vnd.github+json" }
$api = "https://api.github.com/repos/$Repo"

# release notes: the CHANGELOG section for this version
$notes = "See CHANGELOG.md for details."
$cl = Get-Content "CHANGELOG.md" -Raw
$m = [regex]::Match($cl, "(?ms)^## v$([regex]::Escape($version))\b.*?(?=^## |\z)")
if ($m.Success) { $notes = $m.Value.Trim() }

$release = $null
try {
    $release = Invoke-RestMethod -Method Get -Uri "$api/releases/tags/$tag" -Headers $headers
    Info "Release $tag exists (id $($release.id)) - will update asset"
} catch {
    Info "Creating release $tag ..."
    $body = @{
        tag_name         = $tag
        target_commitish = "main"
        name             = "IDForge $tag"
        body             = $notes
        draft            = $false
        prerelease       = $false
    } | ConvertTo-Json
    # Send UTF-8 bytes: Invoke-RestMethod would otherwise encode the JSON
    # body as Latin-1 and GitHub rejects non-ASCII changelog text.
    $release = Invoke-RestMethod -Method Post -Uri "$api/releases" -Headers $headers `
        -Body ([System.Text.Encoding]::UTF8.GetBytes($body)) -ContentType "application/json"
}

# replace existing asset of the same name, then upload
$assetName = Split-Path $setupExe -Leaf
foreach ($a in @($release.assets)) {
    if ($a.name -eq $assetName) {
        Info "Deleting existing asset $assetName ..."
        Invoke-RestMethod -Method Delete -Uri "$api/releases/assets/$($a.id)" -Headers $headers | Out-Null
    }
}
Info "Uploading $assetName ($sizeMB MB) - this can take several minutes ..."
$uploadUrl = "https://uploads.github.com/repos/$Repo/releases/$($release.id)/assets?name=$assetName"
Invoke-RestMethod -Method Post -Uri $uploadUrl -Headers $headers `
    -InFile $setupExe -ContentType "application/octet-stream" | Out-Null

Write-Host ""
Write-Host "Released: $($release.html_url)" -ForegroundColor Green
Write-Host "Asset:    $assetName ($sizeMB MB)" -ForegroundColor Green
