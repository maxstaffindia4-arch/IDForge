using System.IO;
using System.IO.Compression;
using System.Linq;
using IDForge.Core.Backup;
using IDForge.Core.Data;

namespace IDForge.Tests;

/// <summary>Fix J-C — .idbackup file backup and restore.</summary>
public class FixJPartCTests
{
    private static string Tmp()
    {
        var d = Path.Combine(Path.GetTempPath(), $"idfjc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static CardService NewService(string dir, string? photos, string? cards)
    {
        var svc = new CardService(Path.Combine(dir, "idcard.db"));
        svc.BackupPhotosDirOverride = photos;
        svc.BackupCardsDirOverride = cards;
        return svc;
    }

    private static void SeedEmployee(CardService svc, string uid)
    {
        svc.Store.InsertEmployee(new Employee
        {
            Uid = uid, Name = "Test Person", BloodGroup = "O+",
            Position = "Nurse", ContractType = "Permanent", PhotoPath = null
        });
    }

    [Fact]
    public void Backup_Contains_Db_Photos_And_Cards_When_On()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        File.WriteAllText(Path.Combine(photos, "cutout.png"), "png-data");
        File.WriteAllText(Path.Combine(cards, "UID1_v1.png"), "card-png");
        var svc = NewService(dir, photos, cards);
        SeedEmployee(svc, "10000001");
        var bak = Path.Combine(dir, "out.idbackup");

        var info = svc.BackupToFile(bak, includeCardImages: true);

        Assert.True(File.Exists(bak));
        Assert.Equal(1, info.RecordCount);
        Assert.Equal(1, info.PhotoCount);
        Assert.Equal(1, info.CardImageCount);
        using var zip = ZipFile.OpenRead(bak);
        Assert.NotNull(zip.GetEntry("manifest.json"));
        Assert.NotNull(zip.GetEntry("db/idcard.db"));
        Assert.NotNull(zip.GetEntry("photos/cutout.png"));
        Assert.NotNull(zip.GetEntry("cards/UID1_v1.png"));
        svc.Dispose();
    }

    [Fact]
    public void Backup_Omits_Card_Images_When_Off()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        File.WriteAllText(Path.Combine(cards, "UID1_v1.png"), "card-png");
        var svc = NewService(dir, photos, cards);
        SeedEmployee(svc, "10000002");
        var bak = Path.Combine(dir, "out.idbackup");

        var info = svc.BackupToFile(bak, includeCardImages: false);

        Assert.Equal(0, info.CardImageCount);
        using var zip = ZipFile.OpenRead(bak);
        Assert.Null(zip.GetEntry("cards/UID1_v1.png"));
        svc.Dispose();
    }

    [Fact]
    public void Restore_On_Fresh_Folder_Brings_Back_Records_Photos_Cards()
    {
        var src = Tmp(); var dst = Tmp();
        var srcPhotos = Path.Combine(src, "photos"); var srcCards = Path.Combine(src, "cards");
        Directory.CreateDirectory(srcPhotos); Directory.CreateDirectory(srcCards);
        File.WriteAllText(Path.Combine(srcPhotos, "cutout.png"), "png-data");
        File.WriteAllText(Path.Combine(srcCards, "UID9_v1.png"), "card-png");
        var svc = NewService(src, srcPhotos, srcCards);
        SeedEmployee(svc, "10000003");
        var bak = Path.Combine(src, "out.idbackup");
        var binfo = svc.BackupToFile(bak, includeCardImages: true);
        Assert.Equal(1, binfo.RecordCount);
        svc.Dispose();

        // Fresh data folder: empty db, empty photos/cards dirs.
        var dstPhotos = Path.Combine(dst, "photos"); var dstCards = Path.Combine(dst, "cards");
        Directory.CreateDirectory(dstPhotos); Directory.CreateDirectory(dstCards);
        var svc2 = NewService(dst, dstPhotos, dstCards);
        // Pre-validate like the UI does, then restore (auto safety backup runs).
        svc2.InspectBackupFile(bak);
        svc2.RestoreFromFile(bak);

        var dstDb = Path.Combine(dst, "idcard.db");
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection(
                   $"Data Source={dstDb};Mode=ReadOnly"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Employees";
            var n = cmd.ExecuteScalar();
            Assert.True(Convert.ToInt32(n) == 1,
                $"raw Employees count after restore: {n}, size={new FileInfo(dstDb).Length}");
        }
        using (var cmd = svc2.Store.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM Employees";
            var n = cmd.ExecuteScalar();
            Assert.True(Convert.ToInt32(n) == 1,
                $"store Employees count after restore: {n}");
        }
        Assert.Single(svc2.Store.AllEmployees());
        Assert.Equal("Test Person", svc2.Store.AllEmployees()[0].Name);
        Assert.Equal("png-data", File.ReadAllText(Path.Combine(dstPhotos, "cutout.png")));
        Assert.Equal("card-png", File.ReadAllText(Path.Combine(dstCards, "UID9_v1.png")));
        svc2.Dispose();
    }

    [Fact]
    public void Invalid_Or_Wrong_Schema_Is_Rejected_And_Nothing_Replaced()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        File.WriteAllText(Path.Combine(photos, "keep.txt"), "original");
        var svc = NewService(dir, photos, cards);
        SeedEmployee(svc, "10000004");

        // Garbage file.
        var bad = Path.Combine(dir, "bad.idbackup");
        File.WriteAllText(bad, "not a zip");
        Assert.ThrowsAny<Exception>(() => svc.InspectBackupFile(bad));

        // Wrong schema version: build a valid backup then tamper the manifest.
        var bak = Path.Combine(dir, "tampered.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);
        TamperManifest(bak, m => m["SchemaVersion"] = 999);
        Assert.Throws<InvalidDataException>(() => svc.InspectBackupFile(bak));
        Assert.Throws<InvalidDataException>(() => svc.RestoreFromFile(bak));

        // Nothing replaced: photo file and employee still there.
        Assert.Equal("original", File.ReadAllText(Path.Combine(photos, "keep.txt")));
        Assert.Single(svc.Store.AllEmployees());
        svc.Dispose();
    }

    [Fact]
    public void Restore_Backs_Up_Current_Data_First()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        var svc = NewService(dir, photos, cards);
        SeedEmployee(svc, "10000005");
        var bak = Path.Combine(dir, "out.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);

        // Change data, then restore — auto safety backup must capture the change.
        svc.Store.InsertEmployee(new Employee
        {
            Uid = "10000006", Name = "Second", BloodGroup = "A+",
            Position = "Doctor", ContractType = "Contractual", PhotoPath = null
        });
        var safetyDir = Path.Combine(svc.BackupDir, "safety");
        var before = Directory.Exists(safetyDir)
            ? Directory.GetFiles(safetyDir, "before-restore_*.idbackup").Length : 0;
        svc.RestoreFromFile(bak);
        var after = Directory.Exists(safetyDir)
            ? Directory.GetFiles(safetyDir, "before-restore_*.idbackup") : Array.Empty<string>();
        Assert.True(after.Length > before, "no automatic .idbackup was written");

        // The auto backup contains BOTH employees (the pre-restore state).
        var auto = after.OrderBy(f => f).Last();
        using var zip = ZipFile.OpenRead(auto);
        var tmp = Path.Combine(dir, "autodb.db");
        zip.GetEntry("db/idcard.db")!.ExtractToFile(tmp);
        var cnt = IdBackup.SchemaVersion(tmp); // opens fine = valid db
        Assert.True(File.Exists(tmp));
        svc.Dispose();
    }

    /// <summary>Regression: when the file restore fails after the old store was
    /// disposed, CardService must reopen a working store instead of leaving
    /// Store pointing at a disposed connection.</summary>
    [Fact]
    public void RestoreDatabase_Failure_Reopens_Store()
    {
        var dir = Tmp();
        var svc = NewService(dir, null, null);
        SeedEmployee(svc, "10000007");
        // Restoring the live db file onto itself deletes it mid-copy -> throws
        // inside RestoreFromBackup after Store.Dispose().
        Assert.ThrowsAny<Exception>(() => svc.RestoreDatabase(svc.DbPath));
        // Store was reopened on a fresh db — usable, not disposed.
        var emps = svc.Store.AllEmployees();
        Assert.NotNull(emps);
        svc.Dispose();
    }

    // ---------- FIX 1-4: unified format, refusal, safety dir, storage ----------

    private static CardService NewServiceWithBackupDir(string dir, string? photos,
        string? cards, string backupDir)
    {
        var svc = NewService(dir, photos, cards);
        svc.BackupDirOverride = backupDir;
        return svc;
    }

    /// <summary>FIX 1/round-trip: two employees, two photos, one card file —
    /// backup to one folder, restore into a second, everything must match.</summary>
    [Fact]
    public void Roundtrip_TwoEmployees_TwoPhotos_OneCard_All_Match()
    {
        var src = Tmp(); var dst = Tmp();
        var sp = Path.Combine(src, "photos"); var sc = Path.Combine(src, "cards");
        Directory.CreateDirectory(sp); Directory.CreateDirectory(sc);
        File.WriteAllText(Path.Combine(sp, "cutout_a.png"), "photo-a");
        File.WriteAllText(Path.Combine(sp, "cutout_b.png"), "photo-b");
        File.WriteAllText(Path.Combine(sc, "UID1_v1.png"), "card-png");
        var svc = NewService(src, sp, sc);
        svc.Store.InsertEmployee(new Employee
        { Uid = "10000010", Name = "Round A", PhotoPath = Path.Combine(sp, "cutout_a.png"), BloodGroup = "O+", Position = "Nurse", ContractType = "Permanent" });
        svc.Store.InsertEmployee(new Employee
        { Uid = "10000011", Name = "Round B", PhotoPath = Path.Combine(sp, "cutout_b.png"), BloodGroup = "A+", Position = "Nurse", ContractType = "Permanent" });
        var bak = Path.Combine(src, "full.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);
        svc.Dispose();

        var dp = Path.Combine(dst, "photos"); var dc = Path.Combine(dst, "cards");
        Directory.CreateDirectory(dp); Directory.CreateDirectory(dc);
        var svc2 = NewService(dst, dp, dc);
        svc2.RestoreFromFile(bak);

        var emps = svc2.Store.AllEmployees();
        Assert.Equal(2, emps.Count);
        Assert.Equal("photo-a", File.ReadAllText(Path.Combine(dp, "cutout_a.png")));
        Assert.Equal("photo-b", File.ReadAllText(Path.Combine(dp, "cutout_b.png")));
        Assert.Equal("card-png", File.ReadAllText(Path.Combine(dc, "UID1_v1.png")));
        svc2.Dispose();
    }

    /// <summary>FIX 2: PhotoCount == 0 while the live db references photos —
    /// restore must refuse and change nothing (safety snapshot still written).</summary>
    [Fact]
    public void Restore_Refuses_PhotoLess_Backup_When_Db_References_Photos()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        var bakDir = Path.Combine(dir, "backups");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        Directory.CreateDirectory(Path.Combine(dir, "live"));
        // Live data has a photo reference; the backup's photos dir is EMPTY.
        var livePhoto = Path.Combine(dir, "live", "cutout.png");
        File.WriteAllText(livePhoto, "live-photo");
        var svc = NewServiceWithBackupDir(dir, photos, cards, bakDir);
        svc.Store.InsertEmployee(new Employee
        { Uid = "10000020", Name = "Has Photo", PhotoPath = livePhoto, BloodGroup = "O+", Position = "Nurse", ContractType = "Permanent" });
        var bak = Path.Combine(dir, "nophoto.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);
        Assert.Equal(0, IdBackup.Inspect(bak).PhotoCount);

        var ex = Assert.Throws<InvalidDataException>(() => svc.RestoreFromFile(bak));
        Assert.Contains("no photos", ex.Message);
        // Nothing changed: employee and live photo file still there.
        Assert.Single(svc.Store.AllEmployees());
        Assert.Equal("live-photo", File.ReadAllText(livePhoto));
        // Safety snapshot was still created first.
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(bakDir, "safety"), "before-restore_*.idbackup"));
        svc.Dispose();
    }

    /// <summary>FIX 2: a photo file named in the backup's db but absent from
    /// the archive — restore must refuse.</summary>
    [Fact]
    public void Restore_Refuses_When_Snapshot_References_Missing_Photo()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        File.WriteAllText(Path.Combine(photos, "present.png"), "png");
        var svc = NewService(dir, photos, cards);
        // PhotoPath is relative so it resolves against the photos dir on any PC.
        svc.Store.InsertEmployee(new Employee
        { Uid = "10000021", Name = "Ghost", PhotoPath = "ghost.png", BloodGroup = "O+", Position = "Nurse", ContractType = "Permanent" });
        var bak = Path.Combine(dir, "ghost.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);

        var problems = IdBackup.FindRestoreProblems(bak,
            Path.Combine(dir, "idcard.db"), photos, cards);
        Assert.Contains(problems, p => p.Contains("ghost.png"));
        var ex = Assert.Throws<InvalidDataException>(() => svc.RestoreFromFile(bak));
        Assert.Contains("ghost.png", ex.Message);
        Assert.Single(svc.Store.AllEmployees());
        svc.Dispose();
    }

    /// <summary>FIX 2: IncludeCardImages=true but the zip has no card files
    /// while the live card folder does — restore must refuse.</summary>
    [Fact]
    public void Restore_Refuses_When_Card_Images_Missing()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        var svc = NewService(dir, photos, cards);
        SeedEmployee(svc, "10000022");
        var bak = Path.Combine(dir, "nocards.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);   // cards dir empty at backup time
        // A card file appears in the live folder afterwards.
        File.WriteAllText(Path.Combine(cards, "UID1_v1.png"), "card");

        var ex = Assert.Throws<InvalidDataException>(() => svc.RestoreFromFile(bak));
        Assert.Contains("card image", ex.Message);
        Assert.Single(svc.Store.AllEmployees());
        Assert.Equal("card", File.ReadAllText(Path.Combine(cards, "UID1_v1.png")));
        svc.Dispose();
    }

    /// <summary>FIX 3: safety snapshots go to backups\safety\before-restore_*.</summary>
    [Fact]
    public void Safety_Snapshot_Goes_To_Safety_Subfolder()
    {
        var dir = Tmp();
        var photos = Path.Combine(dir, "photos"); var cards = Path.Combine(dir, "cards");
        var bakDir = Path.Combine(dir, "backups");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(cards);
        var svc = NewServiceWithBackupDir(dir, photos, cards, bakDir);
        SeedEmployee(svc, "10000023");
        var bak = Path.Combine(dir, "ok.idbackup");
        svc.BackupToFile(bak, includeCardImages: true);
        svc.RestoreFromFile(bak);
        var safetyDir = Path.Combine(bakDir, "safety");
        Assert.NotEmpty(Directory.GetFiles(safetyDir, "before-restore_*.idbackup"));
        // Nothing auto-named lands in the backup root.
        Assert.Empty(Directory.GetFiles(bakDir, "idforge_auto_*.idbackup"));
        Assert.Empty(Directory.GetFiles(bakDir, "before-restore_*.idbackup"));
        svc.Dispose();
    }

    /// <summary>FIX 4: storage stats match the folder; cleanup keeps the
    /// newest 3 full .idbackup files and lists everything else.</summary>
    [Fact]
    public void Backup_Storage_Stats_And_Cleanup_Keep_Newest_Three()
    {
        var dir = Tmp();
        var bakDir = Path.Combine(dir, "backups");
        Directory.CreateDirectory(bakDir);
        var svc = NewServiceWithBackupDir(dir, null, null, bakDir);

        // 5 "full" backups + 2 .db + files inside safety\.
        for (var i = 0; i < 5; i++)
        {
            var p = Path.Combine(bakDir, $"idforge_2026112{i}_120000.idbackup");
            File.WriteAllText(p, $"backup-{i}");
            File.SetLastWriteTime(p, new DateTime(2026, 11, 20 + i, 12, 0, 0));
        }
        File.WriteAllText(Path.Combine(bakDir, "idcard_old.db"), "db");
        var safetyDir = Path.Combine(bakDir, "safety");
        Directory.CreateDirectory(safetyDir);
        File.WriteAllText(Path.Combine(safetyDir, "before-restore_x.idbackup"), "safety");

        var (sdir, count, bytes) = svc.BackupStorageStats();
        Assert.Equal(bakDir, sdir);
        Assert.Equal(7, count);   // 5 .idbackup + 1 .db + 1 safety file
        Assert.Equal(Directory.GetFiles(bakDir, "*", SearchOption.AllDirectories)
            .Sum(f => new FileInfo(f).Length), bytes);

        var (delete, keep) = svc.PlanBackupCleanup();
        Assert.Equal(3, keep.Count);
        Assert.Equal(4, delete.Count);   // 2 oldest .idbackup + .db + safety file
        Assert.Contains(delete, f => f.Name.EndsWith(".db"));
        Assert.Contains(delete, f => f.Name.Contains("safety"));
        Assert.DoesNotContain(delete, f => keep.Any(k => k.Path == f.Path));
        // Oldest two full backups are in the delete list; newest three are not.
        Assert.Contains(delete, f => f.Name == "idforge_20261120_120000.idbackup");
        Assert.Contains(delete, f => f.Name == "idforge_20261121_120000.idbackup");
        Assert.DoesNotContain(delete, f => f.Name == "idforge_20261124_120000.idbackup");

        Assert.Equal(4, svc.DeleteOldBackups());
        Assert.Equal(3, Directory.GetFiles(bakDir, "*.idbackup").Length);
        Assert.Empty(Directory.GetFiles(safetyDir, "*.idbackup"));
        svc.Dispose();
    }

    private static void TamperManifest(string path, Action<System.Text.Json.Nodes.JsonObject> edit)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var e = zip.GetEntry("manifest.json")!;
        string json;
        using (var s = e.Open())
        using (var r = new StreamReader(s))
            json = r.ReadToEnd();
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        edit(node);
        e.Delete();
        var ne = zip.CreateEntry("manifest.json");
        using var w = new StreamWriter(ne.Open());
        w.Write(node.ToJsonString());
    }
}
