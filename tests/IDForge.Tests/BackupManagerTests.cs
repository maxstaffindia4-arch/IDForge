using System.IO;
using System.Windows;
using System.Windows.Controls;
using IDForge;
using IDForge.Dialogs;
using Xunit;

namespace IDForge.Tests;

/// <summary>Backup manager window: lists root *.idbackup files with details,
/// supports rename + delete row actions, and shows an empty state.</summary>
[Collection("Wpf")]
public class BackupManagerTests
{
    private static string Tmp()
    {
        var d = Path.Combine(Path.GetTempPath(), $"idfbm_{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static CardService NewService(string dir, string backupDir)
    {
        var svc = new CardService(Path.Combine(dir, "idcard.db"));
        svc.BackupDirOverride = backupDir;
        return svc;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
            foreach (var d in Descendants(System.Windows.Media.VisualTreeHelper.GetChild(root, i)))
                yield return d;
    }

    private static List<BackupManagerWindow.BackupRow> Rows(BackupManagerWindow w)
        => ((DataGrid)w.FindName("DgBackups")!).ItemsSource!
            .Cast<BackupManagerWindow.BackupRow>().ToList();

    [Fact]
    public void Lists_Idbackup_Files_Newest_First()
    {
        WpfSta.Run(() =>
        {
            WpfTestHost.EnsureApp();
            var dir = Tmp(); var bak = Tmp();
            var svc = NewService(dir, bak);
            var old = Path.Combine(bak, "old.idbackup");
            var newer = Path.Combine(bak, "new.idbackup");
            File.WriteAllText(old, "x");
            File.WriteAllText(newer, "x");
            File.SetLastWriteTime(old, DateTime.Now.AddDays(-2));
            File.SetLastWriteTime(newer, DateTime.Now);
            // Non-backup files and the safety subfolder are ignored.
            File.WriteAllText(Path.Combine(bak, "notes.txt"), "x");
            Directory.CreateDirectory(Path.Combine(bak, "safety"));
            File.WriteAllText(Path.Combine(bak, "safety", "snap.idbackup"), "x");

            var dlg = new BackupManagerWindow(svc);
            try
            {
                dlg.Show();
                dlg.UpdateLayout();
                var rows = Rows(dlg);
                Assert.Equal(2, rows.Count);
                Assert.Equal("new.idbackup", rows[0].Name);
                Assert.Equal("old.idbackup", rows[1].Name);
                Assert.Equal(bak, ((TextBlock)dlg.FindName("TxtBackupDir")!).Text);
                Assert.Equal(Visibility.Visible, dlg.FindName("DgBackups") is DataGrid g
                    ? g.Visibility : Visibility.Collapsed);
                Assert.Equal(Visibility.Collapsed,
                    ((FrameworkElement)dlg.FindName("PnlEmpty")!).Visibility);
            }
            finally { dlg.Close(); svc.Dispose(); }
        });
    }

    [Fact]
    public void Empty_State_When_No_Backups()
    {
        WpfSta.Run(() =>
        {
            WpfTestHost.EnsureApp();
            var dir = Tmp(); var bak = Tmp();
            var svc = NewService(dir, bak);
            var dlg = new BackupManagerWindow(svc);
            try
            {
                dlg.Show();
                dlg.UpdateLayout();
                Assert.Empty(Rows(dlg));
                Assert.Equal(Visibility.Collapsed,
                    ((FrameworkElement)dlg.FindName("DgBackups")!).Visibility);
                Assert.Equal(Visibility.Visible,
                    ((FrameworkElement)dlg.FindName("PnlEmpty")!).Visibility);
            }
            finally { dlg.Close(); svc.Dispose(); }
        });
    }

    [Fact]
    public void Rename_Moves_File_And_Appends_Extension()
    {
        WpfSta.Run(() =>
        {
            WpfTestHost.EnsureApp();
            var dir = Tmp(); var bak = Tmp();
            var svc = NewService(dir, bak);
            var src = Path.Combine(bak, "before.idbackup");
            File.WriteAllText(src, "x");
            var dlg = new BackupManagerWindow(svc);
            try
            {
                dlg.Show();
                dlg.UpdateLayout();
                var row = Assert.Single(Rows(dlg));
                row.EditText = "my backup";
                dlg.CommitRename(row);
                dlg.UpdateLayout();

                Assert.False(File.Exists(src));
                Assert.True(File.Exists(Path.Combine(bak, "my backup.idbackup")));
                var renamed = Assert.Single(Rows(dlg));
                Assert.Equal("my backup.idbackup", renamed.Name);
            }
            finally { dlg.Close(); svc.Dispose(); }
        });
    }

    [Fact]
    public void Delete_Removes_File_And_Row()
    {
        WpfSta.Run(() =>
        {
            WpfTestHost.EnsureApp();
            var dir = Tmp(); var bak = Tmp();
            var svc = NewService(dir, bak);
            var f = Path.Combine(bak, "gone.idbackup");
            File.WriteAllText(f, "x");
            var asked = new List<string>();
            BackupManagerWindow.ConfirmDeleteBackup = name => { asked.Add(name); return true; };
            var dlg = new BackupManagerWindow(svc);
            try
            {
                dlg.Show();
                dlg.UpdateLayout();
                var row = Assert.Single(Rows(dlg));

                // Click the row's Delete button.
                var btn = Descendants(dlg)
                    .OfType<Button>()
                    .FirstOrDefault(b => b.Content?.ToString() == "Delete"
                        && ReferenceEquals(b.Tag, row));
                Assert.NotNull(btn);
                btn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                dlg.UpdateLayout();

                Assert.Equal(new[] { "gone.idbackup" }, asked);
                Assert.False(File.Exists(f));
                Assert.Empty(Rows(dlg));
            }
            finally
            {
                BackupManagerWindow.ConfirmDeleteBackup = null;
                dlg.Close(); svc.Dispose();
            }
        });
    }
}
