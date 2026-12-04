using System.IO;
using System.Windows.Media.Imaging;
using IDForge.Core;
using IDForge.Core.Backup;
using IDForge.Core.Data;
using IDForge.Core.Issuing;
using IDForge.Core.Photo;
using SkiaSharp;

namespace IDForge;

/// <summary>Orchestrates store + pipeline + render + export for the UI.</summary>
public sealed class CardService : IDisposable
{
    public CardStore Store { get; private set; }
    public PhotoPipeline Pipeline { get; }
    /// <summary>Test seam: redirect the photo store location.</summary>
    internal string? PhotoCacheDirOverride;
    public string PhotoCacheDir => PhotoCacheDirOverride ?? _photoCacheDir;
    private readonly string _photoCacheDir;

    // In-memory cache keyed by (path, file stamp, bg mode, pipeline version).
    // Bump PipelineVersion whenever processing logic changes.
    private const int PipelineVersion = 1;
    private readonly string _dbPath;
    private readonly Dictionary<string, PhotoJob> _processCache = new();

    public CardService(string? dbPath = null)
    {
        AppPaths.MigrateLegacyDatabase();
        _dbPath = dbPath ?? AppPaths.DbPath;
        Store = new CardStore(_dbPath);
        Pipeline = new PhotoPipeline();
        _photoCacheDir = AppPaths.PhotosDir;
        Directory.CreateDirectory(_photoCacheDir);
        CleanupStalePhotoCache();
    }

    public static string DefaultDbPath => AppPaths.DbPath;
    /// <summary>Database file path — used to open short-lived stores on
    /// background threads so they never share the UI store's connection.</summary>
    public string DbPath => _dbPath;

    /// <summary>Renders a card preview bitmap.</summary>
    public static SKBitmap RenderCard(string name, string blood, string position,
        string uid, string contractType, DateOnly printDate, SKBitmap? windowImage)
    {
        var validUntil = Validity.CalculateValidUntil(printDate, contractType);
        return CardRenderer.Render(new CardData(
            name, blood, position, uid,
            Validity.FormatValidity(validUntil),
            windowImage));
    }

    /// <summary>Processes an uploaded photo: returns cutout (cached) + auto transform + window image.</summary>
    /// <summary>Convenience overload: true = auto (plain-white default), false = keep as-is.</summary>
    public PhotoJob ProcessPhoto(string path, bool removeBackground)
        => ProcessPhoto(path, removeBackground ? BgMode.PlainWhite : BgMode.Keep);

    public PhotoJob ProcessPhoto(string path, BgMode mode = BgMode.PlainWhite)
    {
        var key = ProcessCacheKey(path, mode);
        if (_processCache.TryGetValue(key, out var hit) && hit.Cutout != null)
        {
            // Cache owns its bitmaps; hand the caller fresh copies.
            var win = hit.AutoTransform != null
                ? PhotoPipeline.ComposeWindow(hit.Cutout, hit.AutoTransform)
                : null;
            return new PhotoJob(hit.Cutout.Copy(), hit.AutoTransform, win, hit.Warning, hit.BgMethod);
        }

        var warning = PhotoPipeline.ValidatePhoto(path, out var image);
        if (image == null && warning != null && warning.StartsWith("Cannot read image"))
        {
            // SkiaSharp rejected the file — try the WPF decoder, which handles
            // more PNG variants (odd bit depths, tRNS, unusual profiles).
            image = DecodeWithWpf(path);
            if (image != null)
            {
                var w2 = PhotoPipeline.CheckImage(image);
                if (w2 != null && w2.StartsWith("Photo appears blank"))
                {
                    image.Dispose();
                    image = null;
                }
                warning = w2 ?? warning;
            }
        }
        if (image == null)
            return new PhotoJob(null, null, null, warning ?? "Cannot load photo.");

        var result = Pipeline.Process(image, mode);
        image.Dispose();
        var window = PhotoPipeline.ComposeWindow(result.Cutout, result.AutoTransform);
        var job = new PhotoJob(result.Cutout, result.AutoTransform, window,
            result.Warning ?? warning, result.BgMethod);
        if (job.Cutout != null)
            _processCache[key] = new PhotoJob(job.Cutout.Copy(), job.AutoTransform, null, job.Warning, job.BgMethod);
        return job;
    }

    private static string ProcessCacheKey(string path, BgMode mode)
    {
        try
        {
            var fi = new FileInfo(path);
            return $"{PipelineVersion}|{mode}|{path}|{(fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "missing")}";
        }
        catch { return $"{PipelineVersion}|{mode}|{path}|err"; }
    }

    /// <summary>Last-resort decode via WPF BitmapDecoder -> BGRA pixels.</summary>
    private static SKBitmap? DecodeWithWpf(string path)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(path);
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            int w = bi.PixelWidth, h = bi.PixelHeight;
            if (w <= 0 || h <= 0) return null;
            var pixels = new byte[w * h * 4];
            bi.CopyPixels(pixels, w * 4, 0);
            var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            pixels.AsSpan().CopyTo(bmp.GetPixelSpan());
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Recomposes window image after manual nudge.</summary>
    public static SKBitmap ComposeWindow(SKBitmap cutout, WindowTransform t)
        => PhotoPipeline.ComposeWindow(cutout, t);

    /// <summary>Persists the cutout for an employee (cache for reprints).</summary>
    public string CachePhoto(SKBitmap cutout, string uid)
    {
        var digits = Uid.Normalize(uid);
        var safe = digits != null && Uid.IsValid(digits)
            ? Uid.FileToken(digits)
            : string.Concat(uid.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var path = Path.Combine(PhotoCacheDir, Config.CacheFileName(safe));
        using var image = SKImage.FromBitmap(cutout);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>
    /// Deletes cached cutouts written by an older pipeline version (unversioned or
    /// different vN_ prefix) and clears DB references to them so they regenerate.
    /// </summary>
    private void CleanupStalePhotoCache()
    {
        try
        {
            var prefix = Config.PipelineVersion + "_";
            var stale = Directory.GetFiles(PhotoCacheDir, "*.png")
                .Where(f => !Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal))
                .ToList();
            if (stale.Count == 0) return;
            foreach (var f in stale) File.Delete(f);
            Store.ClearPhotoPaths(stale);
        }
        catch { /* cache cleanup is best-effort */ }
    }

    public static SKBitmap? LoadCachedPhoto(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        var bmp = SKBitmap.Decode(path);
        if (bmp == null) return null;
        // Reconstruct transform is not stored; for reprint we re-derive a cover fit
        // (photo already cut out, so cover-fit centers it reasonably)
        return bmp;
    }

    /// <summary>Saves employee + card issue, returns issue id. Throws on duplicate UID.</summary>
    public (Employee employee, CardIssue issue) SaveCard(
        string uid, string name, string blood, string position, string contract,
        DateOnly printDate, string? photoPath)
    {
        var existing = Store.FindEmployeeByUid(uid);
        Employee emp;
        if (existing == null)
        {
            emp = new Employee
            {
                Uid = uid, Name = name, BloodGroup = blood,
                Position = position, ContractType = contract,
                PhotoPath = photoPath
            };
            emp.Id = Store.InsertEmployee(emp);
        }
        else
        {
            emp = existing;
            emp.Name = name; emp.BloodGroup = blood; emp.Position = position;
            emp.ContractType = contract; emp.PhotoPath = photoPath ?? emp.PhotoPath;
            Store.UpdateEmployee(emp);
        }

        var validUntil = Validity.CalculateValidUntil(printDate, emp.ContractType);
        var issue = new CardIssue
        {
            EmployeeId = emp.Id,
            Version = Store.NextIssueVersion(emp.Id),
            PrintDate = printDate,
            ValidUntil = validUntil
        };
        issue.Id = Store.InsertIssue(issue);
        return (emp, issue);
    }

    /// <summary>Renders and exports a card for an employee+issue. Returns output paths.
    /// pngPath, when given, is the exact destination for the PNG (PDF goes alongside).</summary>
    public (string pdf, string png) ExportCard(Employee emp, CardIssue issue, SKBitmap? cutout = null, string? pngPath = null)
    {
        string pdf, png;
        if (pngPath != null)
        {
            png = Path.GetFullPath(pngPath);
            var chosenDir = Path.GetDirectoryName(png);
            if (!string.IsNullOrEmpty(chosenDir)) Directory.CreateDirectory(chosenDir);
            pdf = Path.ChangeExtension(png, ".pdf");
        }
        else
        {
            var outDir = AppPaths.OutputDir;
            Directory.CreateDirectory(outDir);
            var empDigits = Uid.Normalize(emp.Uid);
            var safe = empDigits != null && Uid.IsValid(empDigits)
                ? Uid.FileToken(empDigits)
                : string.Concat(emp.Uid.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            pdf = Path.Combine(outDir, $"{safe}_v{issue.Version}.pdf");
            png = Path.Combine(outDir, $"{safe}_v{issue.Version}.png");
        }

        using var card = BuildIssueCard(emp, issue, cutout);
        Exporter.ExportPng(card, png);
        Exporter.ExportPdf(card, pdf);
        return (pdf, png);
    }

    /// <summary>
    /// Renders the stored card for an employee+issue exactly as issued
    /// (J-D: stored per-issue photo is canonical). Caller disposes the bitmap.
    /// </summary>
    internal SKBitmap BuildIssueCard(Employee emp, CardIssue issue, SKBitmap? cutout = null)
    {
        SKBitmap? window = null;
        // J-D: the stored per-issue photo is canonical — it reproduces the
        // original issue exactly and survives the source photo being moved.
        var storedCutout = issue.PhotoCutoutPath != null
            ? StoredPhotos.LoadCutout(PhotoCacheDir, issue.PhotoCutoutPath) : null;
        if (storedCutout != null)
        {
            var t = StoredPhotos.ReadSettings(issue.PhotoSettingsJson)?.Transform
                ?? WindowComposer.CenterCover(storedCutout);
            window = PhotoPipeline.ComposeWindow(storedCutout, t);
            storedCutout.Dispose();
        }
        else if (cutout != null)
            window = PhotoPipeline.ComposeWindow(cutout, WindowComposer.CenterCover(cutout));
        else if (emp.PhotoPath != null)
        {
            var cached = LoadCachedPhoto(emp.PhotoPath);
            if (cached != null) window = PhotoPipeline.ComposeWindow(cached, WindowComposer.CenterCover(cached));
        }
        return RenderCard(emp.Name, emp.BloodGroup, emp.Position,
            emp.Uid, emp.ContractType, issue.PrintDate, window);
    }

    /// <summary>
    /// "Save card as…" (records parity D11): writes a single PNG or PDF copy of
    /// the stored card to the chosen path. Returns the path written.
    /// </summary>
    public string ExportCardAs(Employee emp, CardIssue issue, string path, bool pdf)
    {
        path = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var card = BuildIssueCard(emp, issue);
        if (pdf) Exporter.ExportPdf(card, path);
        else Exporter.ExportPng(card, path);
        return path;
    }

    // ---------- records management ----------

    /// <summary>Test seam: redirect the backup folder.</summary>
    internal string? BackupDirOverride;
    /// <summary>Settings "Backup folder" (S8); empty setting = app-data default.</summary>
    public string BackupDir => BackupDirOverride ?? AppSettings.BackupFolder;

    /// <summary>Consistent snapshot via VACUUM INTO. Returns backup path.</summary>
    public string BackupDatabase()
    {
        // Second-resolution names collide when backing up twice quickly —
        // VACUUM INTO refuses an existing file, so suffix until unique.
        string path;
        var i = 0;
        do
        {
            path = Path.Combine(BackupDir,
                $"idcard_{DateTime.Now:yyyyMMdd_HHmmss}{(i == 0 ? "" : $"_{i}")}.db");
            i++;
        } while (File.Exists(path));
        path = Store.BackupTo(path);
        Store.LogAudit(null, "backup", $"Database backed up to {path}");
        return path;
    }

    /// <summary>Restores a backup file. Backs up the current DB first.</summary>
    public string RestoreDatabase(string backupPath)
    {
        if (!File.Exists(backupPath)) throw new FileNotFoundException("Backup not found.", backupPath);
        var safety = BackupDatabase();
        Store.Dispose();
        try
        {
            CardStore.RestoreFromBackup(backupPath, _dbPath);
        }
        catch
        {
            // Restore failed after the old store was disposed — reopen on the
            // (possibly partially replaced) DB file so the app keeps working.
            Store = new CardStore(_dbPath);
            throw;
        }
        Store = new CardStore(_dbPath);
        Store.LogAudit(null, "restore", $"Restored from {backupPath} (safety copy: {safety})");
        return safety;
    }

    /// <summary>Test seams: redirect backup/restore file locations.</summary>
    internal string? BackupPhotosDirOverride;
    internal string? BackupCardsDirOverride;
    private string EffectivePhotosDir => BackupPhotosDirOverride ?? AppPaths.PhotosDir;
    private string? EffectiveCardsDir => BackupCardsDirOverride ?? AppSettings.SaveFolder;

    /// <summary>Writes a .idbackup file (db snapshot + photos + card images).</summary>
    public IdBackup.Info BackupToFile(string path, bool includeCardImages)
    {
        var info = IdBackup.Create(_dbPath, EffectivePhotosDir,
            EffectiveCardsDir, includeCardImages, path);
        Store.LogAudit(null, "backup-file", $"Backup file {path}: {info.RecordCount} records");
        return info;
    }

    /// <summary>Validates a .idbackup against the current schema; returns its info.</summary>
    public IdBackup.Info InspectBackupFile(string path)
        => IdBackup.Validate(path, IdBackup.SchemaVersion(_dbPath));

    /// <summary>Automatic safety .idbackup into backups\safety\ — kept apart
    /// from the user's own backups so the folder stays readable.</summary>
    public string CreateSafetyBackup(string tag)
    {
        var dir = Path.Combine(BackupDir, "safety");
        Directory.CreateDirectory(dir);
        string path;
        var i = 0;
        do
        {
            path = Path.Combine(dir,
                $"{tag}_{DateTime.Now:yyyyMMdd_HHmmss}{(i == 0 ? "" : $"_{i}")}.idbackup");
            i++;
        } while (File.Exists(path));
        BackupToFile(path, includeCardImages: true);
        return path;
    }

    /// <summary>Stats for the Settings backup panel: folder, file count, size.</summary>
    public (string Dir, int FileCount, long Bytes) BackupStorageStats()
    {
        var dir = BackupDir;
        if (!Directory.Exists(dir)) return (dir, 0, 0);
        long bytes = 0; var count = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        { count++; try { bytes += new FileInfo(f).Length; } catch { } }
        return (dir, count, bytes);
    }

    /// <summary>A backup file the cleanup would delete, with display info.</summary>
    public sealed record BackupFileInfo(string Path, string Name, long Bytes, DateTime Modified);

    /// <summary>Files "Delete old backups" would remove: everything under the
    /// backup folder except the newest 3 full .idbackup files in the root.</summary>
    public (List<BackupFileInfo> Delete, List<BackupFileInfo> Keep) PlanBackupCleanup()
    {
        var dir = BackupDir;
        var all = new List<BackupFileInfo>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var fi = new FileInfo(f);
                all.Add(new BackupFileInfo(f, Path.GetRelativePath(dir, f), fi.Length, fi.LastWriteTime));
            }
        // "Full" backups live in the root and are not auto/safety snapshots.
        var keepCandidates = all
            .Where(f => !f.Name.Contains(Path.DirectorySeparatorChar)
                && f.Name.EndsWith(".idbackup", StringComparison.OrdinalIgnoreCase)
                && !f.Name.StartsWith("idforge_auto_", StringComparison.OrdinalIgnoreCase)
                && !f.Name.StartsWith("before-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Modified).Take(3).ToList();
        var keepPaths = new HashSet<string>(keepCandidates.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        return (all.Where(f => !keepPaths.Contains(f.Path)).ToList(), keepCandidates);
    }

    /// <summary>Deletes the files PlanBackupCleanup marked for removal.</summary>
    public int DeleteOldBackups()
    {
        var (delete, _) = PlanBackupCleanup();
        var n = 0;
        foreach (var f in delete)
        {
            try { File.Delete(f.Path); n++; } catch { }
        }
        return n;
    }

    /// <summary>
    /// Restores a .idbackup: backs up current data automatically first,
    /// replaces db + photos + card images, reopens the store.
    /// </summary>
    public IdBackup.Info RestoreFromFile(string path)
    {
        var schema = IdBackup.SchemaVersion(_dbPath);
        // Safety snapshot first — even a refused restore leaves one behind.
        var safety = CreateSafetyBackup("before-restore");
        // Refuse backups that would lose photos or card files (FIX 2).
        var problems = IdBackup.FindRestoreProblems(path, _dbPath,
            EffectivePhotosDir, EffectiveCardsDir);
        if (problems.Count > 0)
            throw new InvalidDataException(
                "Backup is incomplete — nothing was changed:\n\n" +
                string.Join("\n", problems.Select(p => "• " + p)));
        Store.Dispose();
        IdBackup.Info info;
        try
        {
            info = IdBackup.Restore(path, _dbPath, EffectivePhotosDir,
                EffectiveCardsDir, schema);
        }
        catch
        {
            Store = new CardStore(_dbPath);
            throw;
        }
        Store = new CardStore(_dbPath);
        Store.LogAudit(null, "restore-file",
            $"Restored {path} (auto safety backup: {safety})");
        return info;
    }

    /// <summary>Exports all records (including deleted) to CSV or JSON file.</summary>
    public string ExportRecords(string path, bool json)
    {
        var rows = RecordsExporter.Collect(Store, includeDeleted: true);
        var text = json ? RecordsExporter.ToJson(rows) : RecordsExporter.ToCsv(rows);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>
    /// Edits an employee record. If contract type or print date changed, a new
    /// card issue version is created with recalculated validity. UID changes are
    /// allowed (caller must have confirmed + checked duplicates).
    /// </summary>
    public CardIssue? EditRecord(Employee emp, string name, string blood, string position,
        string contract, DateOnly printDate, bool uidChanged)
        => Store.EditEmployee(emp, name, blood, position, contract, printDate, uidChanged);

    public void Dispose()
    {
        Store.Dispose();
        Pipeline.Dispose();
    }
}

public sealed record PhotoJob(
    SKBitmap? Cutout,
    WindowTransform? AutoTransform,
    SKBitmap? WindowImage,
    string? Warning,
    string? BgMethod = null);
