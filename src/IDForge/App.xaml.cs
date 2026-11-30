using System.Configuration;
using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace IDForge;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogCrash(ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.SetObserved();
        };
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Stamp a clean exit so the next launch can tell a crash apart from
        // normal shutdown (OnExit never runs on a hard crash or kill).
        try
        {
            File.WriteAllText(IDForge.Core.AppPaths.CleanExitPath,
                DateTime.UtcNow.ToString("O"));
        }
        catch { }
        base.OnExit(e);
    }

    /// <summary>True when crash.log has entries written after the last clean
    /// exit — i.e. the previous run ended abnormally.</summary>
    internal static bool HasUnreportedCrash()
        => HasUnreportedCrash(IDForge.Core.AppPaths.CrashLogPath,
            IDForge.Core.AppPaths.CleanExitPath);

    internal static bool HasUnreportedCrash(string crashPath, string cleanPath)
    {
        try
        {
            if (!File.Exists(crashPath)) return false;
            var info = new FileInfo(crashPath);
            if (info.Length == 0) return false;
            if (!File.Exists(cleanPath)) return true;
            return info.LastWriteTimeUtc > File.GetLastWriteTimeUtc(cleanPath);
        }
        catch { return false; }
    }

    /// <summary>Shows the crash-report dialog once per abnormal exit.</summary>
    internal static void MaybeShowCrashReport(Window? owner)
    {
        if (!HasUnreportedCrash()) return;
        Dialogs.AppDialog.ShowCrashReport(owner, IDForge.Core.AppPaths.CrashLogPath);
    }

    internal static void LogCrash(Exception ex, bool notify = true)
    {
        try
        {
            var path = IDForge.Core.AppPaths.CrashLogPath;
            File.AppendAllText(path,
                $"{DateTime.Now:O}\n{ex}\n\n");
            if (notify)
                MessageBox.Show($"Error: {ex.Message}\n\nDetails in crash.log", "IDForge",
                    MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}
