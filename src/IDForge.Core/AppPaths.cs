namespace IDForge.Core;

/// <summary>
/// Writable per-user data directory. Installed apps live under Program Files
/// (read-only), so all mutable state goes to %LOCALAPPDATA%\IDForge.
/// </summary>
public static class AppPaths
{
    /// <summary>Written into the install folder by the installer — its presence
    /// next to the exe marks this as the installed copy.</summary>
    public const string MarkerFileName = "installed.marker";
    public const string InstalledDirName = "IDForge";
    public const string DevDirName = "IDForge-Dev";

    public static string DataDir { get; } = ResolveDataDir();
    public static string DbPath => Path.Combine(DataDir, "idcard.db");
    public static string PhotosDir => Path.Combine(DataDir, "photos");
    public static string OutputDir => Path.Combine(DataDir, "output");
    public static string BackupsDir => Path.Combine(DataDir, "backups");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string OptionsPath => Path.Combine(DataDir, "card-options.json");
    public static string CrashLogPath => Path.Combine(DataDir, "crash.log");
    public static string CleanExitPath => Path.Combine(DataDir, "clean-exit.txt");

    private static string ResolveDataDir()
        => ResolveDataDir(
            Environment.GetEnvironmentVariable("IDFORGE_DATA_DIR"),
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// IDFORGE_DATA_DIR redirects all mutable state — used by the test
    /// suite (never touch the owner's real data) and for running a
    /// portable/scratch instance; it overrides the installed/dev split.
    /// Otherwise the installed copy (marker file next to the exe, written by
    /// the installer) uses %LOCALAPPDATA%\IDForge and every other build
    /// (dev, publish) uses %LOCALAPPDATA%\IDForge-Dev so the two never share
    /// a database. Parameters are injectable for tests.
    /// </summary>
    internal static string ResolveDataDir(string? envDir, string exeDir, string localAppData)
    {
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            var dir0 = Path.GetFullPath(envDir);
            Directory.CreateDirectory(dir0);
            return dir0;
        }
        var name = File.Exists(Path.Combine(exeDir, MarkerFileName))
            ? InstalledDirName : DevDirName;
        var dir = Path.Combine(localAppData, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// One-time migration: if a database exists next to the exe (dev/portable
    /// runs) and none exists yet in the data dir, copy it over.
    /// </summary>
    public static void MigrateLegacyDatabase()
    {
        try
        {
            var legacy = Path.Combine(AppContext.BaseDirectory, "idcard.db");
            if (File.Exists(legacy) && !File.Exists(DbPath))
                File.Copy(legacy, DbPath);
        }
        catch { }
    }
}
