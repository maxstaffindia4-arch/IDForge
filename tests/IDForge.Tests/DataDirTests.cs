using IDForge.Core;
using Xunit;

namespace IDForge.Tests;

/// <summary>Data-dir split: the installed copy (installed.marker next to the
/// exe, written by the installer) uses %LOCALAPPDATA%\IDForge; every other
/// build uses %LOCALAPPDATA%\IDForge-Dev; IDFORGE_DATA_DIR overrides both.
/// All paths are injected temp dirs — the live profile is never touched.</summary>
public class DataDirTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "idforge-datadir-" + Guid.NewGuid().ToString("N"));

    private string ExeDir(bool marker)
    {
        var d = Path.Combine(_root, marker ? "installed" : "dev");
        Directory.CreateDirectory(d);
        if (marker) File.WriteAllText(Path.Combine(d, AppPaths.MarkerFileName), "");
        return d;
    }

    private string LocalAppData => Path.Combine(_root, "localappdata");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Marker_Present_Resolves_To_IDForge()
    {
        var dir = AppPaths.ResolveDataDir(null, ExeDir(marker: true), LocalAppData);
        Assert.Equal(Path.Combine(LocalAppData, "IDForge"), dir);
    }

    [Fact]
    public void Marker_Absent_Resolves_To_IDForge_Dev()
    {
        var dir = AppPaths.ResolveDataDir(null, ExeDir(marker: false), LocalAppData);
        Assert.Equal(Path.Combine(LocalAppData, "IDForge-Dev"), dir);
    }

    [Fact]
    public void Env_Override_Beats_Marker()
    {
        var envDir = Path.Combine(_root, "scratch");
        var dir = AppPaths.ResolveDataDir(envDir, ExeDir(marker: true), LocalAppData);
        Assert.Equal(Path.GetFullPath(envDir), dir);
    }

    [Fact]
    public void Env_Override_Beats_No_Marker()
    {
        var envDir = Path.Combine(_root, "scratch2");
        var dir = AppPaths.ResolveDataDir(envDir, ExeDir(marker: false), LocalAppData);
        Assert.Equal(Path.GetFullPath(envDir), dir);
    }
}
