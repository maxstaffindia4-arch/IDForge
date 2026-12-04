# Releasing IDForge

One command builds, verifies, and (optionally) publishes a GitHub release:

```powershell
tools\release.ps1                 # build + verify installer only
tools\release.ps1 -Publish        # build, verify, create/update GitHub release
```

## What the script guarantees

| Step | Guard | Failure means |
|---|---|---|
| Clean `publish\idforge` | folder deleted before publish | stale `hostfxr.dll`/`coreclr.dll`/framework DLLs from older builds would be packaged and hijack .NET resolution at launch |
| Publish | `dotnet publish src\IDForge -c Release -r win-x64 --self-contained true -o publish\idforge` | same command as `tools\review.ps1` — self-contained, no .NET needed on user PCs |
| Self-contained check | `IDForge.runtimeconfig.json` must contain `"includedFrameworks"`; `coreclr.dll`, `hostfxr.dll`, `IDForge.exe` must exist | framework-dependent build → "You must install or update .NET" on launch. **Script stops.** |
| Installer compile | `ISCC.exe` (Inno Setup 6/7, user or Program Files) on `installer\idforge.iss` | bad/missing installer script |
| Size check | setup exe must be 150–400 MB (correct build ≈ **241 MB**) | wrong payload (e.g. framework-dependent ~470 MB, or missing models) |
| Release | tag `v<X.Y.Z>` from `IDForge.csproj`; notes extracted from `CHANGELOG.md`; same-name asset replaced | — |

## Rules that must never be broken

1. **Always clean `publish\idforge` before publishing.** `dotnet publish`
   does not remove old files. A framework-dependent publish on top of an old
   self-contained folder produces a mixed payload whose app-local
   `hostfxr.dll` makes Windows look for .NET *inside the install folder* —
   the "You must install or update .NET" bug (v1.3.0 incident, Dec 2026).
2. **The publish command is fixed:** `-r win-x64 --self-contained true`.
   Do not publish without these flags for distribution.
3. **Version bumps** touch three places: `src\IDForge\IDForge.csproj`
   (`Version`, `AssemblyVersion`, `FileVersion`, `InformationalVersion`),
   `installer\idforge.iss` (`MyAppVersion`), and a new `CHANGELOG.md` entry.
4. **GitHub auth** comes from `git credential fill` (Windows Credential
   Manager) — the same credential used for `git push`.

## Manual fallback

If the script can't run (e.g. no GitHub credential), do the steps by hand
and apply the same checks:

```powershell
Remove-Item publish\idforge -Recurse -Force
dotnet publish src\IDForge -c Release -r win-x64 --self-contained true -o publish\idforge
# verify: publish\idforge\IDForge.runtimeconfig.json contains "includedFrameworks"
& "C:\Users\$env:USERNAME\AppData\Local\Programs\Inno Setup 7\ISCC.exe" installer\idforge.iss
# verify dist\IDForge-Setup-<ver>.exe is ~241 MB before uploading anywhere
```
