using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IDForge.Core.Backup;

namespace IDForge.Dialogs;

/// <summary>
/// Backup manager (backup parity): lists the .idbackup files in the backup
/// folder with per-file details, and offers Restore / Rename / Delete row
/// actions plus "Restore from file…", "Back up now" and "Open folder".
/// Root *.idbackup files only — safety snapshots live in the safety\ subfolder.
/// </summary>
public partial class BackupManagerWindow : Window
{
    private readonly CardService _svc;
    private readonly MainWindow? _owner;
    private readonly List<BackupRow> _rows = new();
    private bool _inspecting;

    /// <summary>Test hook: replaces the delete-backup confirm dialog.</summary>
    internal static Func<string, bool>? ConfirmDeleteBackup;

    /// <summary>One backup file row. The counts line stays hidden until the
    /// background inspect pass fills it (hidden entirely when unreadable).</summary>
    public sealed class BackupRow : INotifyPropertyChanged
    {
        public required string Path { get; init; }
        public string Name { get; init; } = "";
        public DateTime Modified { get; init; }
        public long Bytes { get; init; }

        public string DateText => Modified.ToString("dd/MM/yyyy HH:mm");
        public string SizeText => Bytes >= 1048576 ? $"{Bytes / 1048576.0:F1} MB" : $"{Bytes / 1024.0:F0} KB";

        private string _countsText = "";
        public string CountsText { get => _countsText; private set => Set(ref _countsText, value); }
        public bool HasCounts => Info != null;

        /// <summary>Set once InspectBackupFile succeeds; null = unreadable.</summary>
        public IdBackup.Info? Info { get; private set; }
        public bool Inspected { get; private set; }

        public void SetInspected(IdBackup.Info? info)
        {
            Info = info;
            Inspected = true;
            CountsText = info == null ? ""
                : $"{Plural(info.RecordCount, "card")} · {Plural(info.PhotoCount, "photo")} · {Plural(info.CardImageCount, "image")}";
            OnPropertyChanged(nameof(Inspected));
            OnPropertyChanged(nameof(HasCounts));
        }

        private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

        private bool _isEditing;
        public bool IsEditing { get => _isEditing; set { Set(ref _isEditing, value); OnPropertyChanged(nameof(IsNotEditing)); } }
        public bool IsNotEditing => !_isEditing;
        public string EditText { get; set; } = "";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            OnPropertyChanged(name);
        }
        private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public BackupManagerWindow(CardService svc, MainWindow? owner = null)
    {
        InitializeComponent();
        _svc = svc;
        _owner = owner;
        if (owner != null) Owner = owner;
        TxtBackupDir.Text = _svc.BackupDir;
        SizeColumnsAndMinWidth();
        Reload();
    }

    /// <summary>Fixed columns are sized to their longest possible value and
    /// the window's MinWidth is derived from them, so the table can never be
    /// clipped — the Name column is the only flexible one and no horizontal
    /// scrolling is possible.</summary>
    private void SizeColumnsAndMinWidth()
    {
        // Cell text gets ~10px of horizontal cell padding; add a small buffer.
        const double cellPad = 12;

        ColDate.Width = new DataGridLength(
            Measure("00/00/0000 00:00", 12, FontFamily) + cellPad);
        // Longest size text: 7 digits + "." + " MB"/" KB" (e.g. "1048575 KB").
        ColSize.Width = new DataGridLength(
            Measure("1048575 KB", 12, FontFamily) + cellPad);
        // Three buttons: text + Padding 10,0 each side + 6px gaps, right-aligned.
        var actions = Measure("Restore", 11, FontFamily) + 20
                    + Measure("Rename", 11, FontFamily) + 20
                    + Measure("Delete", 11, FontFamily) + 20
                    + 12 + cellPad;
        ColActions.Width = new DataGridLength(actions);

        var tableWidth = ColDate.Width.Value + ColSize.Width.Value
                       + ColActions.Width.Value + ColName.MinWidth;
        // Content margin is 20px each side; the card border adds 2px.
        MinWidth = Math.Ceiling(tableWidth + 42);
    }

    private static double Measure(string text, double em, FontFamily font)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            em, Brushes.Black, 1.0);
        return ft.Width;
    }

    private void Reload()
    {
        _rows.Clear();
        var dir = _svc.BackupDir;
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*.idbackup")
                         .OrderByDescending(f => File.GetLastWriteTime(f)))
            {
                var fi = new FileInfo(f);
                _rows.Add(new BackupRow
                {
                    Path = fi.FullName,
                    Name = fi.Name,
                    Modified = fi.LastWriteTime,
                    Bytes = fi.Length
                });
            }
        }
        DgBackups.ItemsSource = null;
        DgBackups.ItemsSource = _rows;
        var empty = _rows.Count == 0;
        DgBackups.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        PnlEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        InspectRowsAsync();
    }

    /// <summary>Reads each backup's manifest off the UI thread so the window
    /// opens instantly even with many/large files.</summary>
    private void InspectRowsAsync()
    {
        if (_inspecting) return;
        var rows = _rows.Where(r => !r.Inspected).ToList();
        if (rows.Count == 0) return;
        _inspecting = true;
        Task.Run(() =>
        {
            foreach (var row in rows)
            {
                IdBackup.Info? info = null;
                try { info = _svc.InspectBackupFile(row.Path); } catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    if (_rows.Contains(row)) row.SetInspected(info);
                });
            }
        }).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            _inspecting = false;
            InspectRowsAsync();   // pick up rows added by a mid-pass Reload
        }));
    }

    // ---------- row actions ----------

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupRow row) return;
        if (_owner == null) return;
        if (_owner.RestoreBackupFile(row.Path))
        {
            _owner.RefreshBackupCard();
            Close();
        }
        else Reload();
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupRow row) return;
        foreach (var r in _rows) r.IsEditing = false;
        row.EditText = Path.GetFileNameWithoutExtension(row.Name);
        row.IsEditing = true;
        // Focus + select the edit box once the cell template has swapped.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            var box = FindVisualChild<TextBox>(DgBackups, b => b.DataContext == row);
            box?.Focus();
            box?.SelectAll();
        }));
    }

    private void RenameSave_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BackupRow row)
            CommitRename(row);
    }

    private void RenameCancel_Click(object sender, RoutedEventArgs e)
    {
        if (((sender as FrameworkElement)?.DataContext as BackupRow) is BackupRow row)
            row.IsEditing = false;
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not BackupRow row) return;
        if (e.Key == Key.Enter) { CommitRename(row); e.Handled = true; }
        else if (e.Key == Key.Escape) { row.IsEditing = false; e.Handled = true; }
    }

    internal void CommitRename(BackupRow row)
    {
        var stem = (row.EditText ?? "").Trim();
        if (stem.Length == 0) { row.IsEditing = false; return; }
        foreach (var c in Path.GetInvalidFileNameChars())
            stem = stem.Replace(c.ToString(), "");
        if (stem.Length == 0) { row.IsEditing = false; return; }
        var newName = stem.EndsWith(".idbackup", StringComparison.OrdinalIgnoreCase)
            ? stem : stem + ".idbackup";
        var newPath = Path.Combine(_svc.BackupDir, newName);
        if (string.Equals(newPath, row.Path, StringComparison.OrdinalIgnoreCase))
        { row.IsEditing = false; return; }
        if (File.Exists(newPath))
        {
            AppDialog.Error(this, "Backups", "Rename failed",
                $"A file named \"{newName}\" already exists in the backup folder.");
            return;
        }
        try
        {
            File.Move(row.Path, newPath);
        }
        catch (Exception ex)
        {
            AppDialog.Error(this, "Backups", "Rename failed", ex.Message);
            return;
        }
        row.IsEditing = false;
        Reload();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BackupRow row) return;
        var ok = ConfirmDeleteBackup?.Invoke(row.Name)
            ?? AppDialog.Confirm(this, "Delete backup", "Delete this backup?",
                $"{row.Name}\n\nThis can't be undone.",
                "Delete", destructive: true);
        if (!ok) return;
        try { File.Delete(row.Path); }
        catch (Exception ex)
        {
            AppDialog.Error(this, "Backups", "Delete failed", ex.Message);
            return;
        }
        _rows.Remove(row);
        RefreshView();
        _owner?.RefreshBackupCard();
    }

    // ---------- footer / header ----------

    private void BackUpNow_Click(object sender, RoutedEventArgs e)
    {
        if (_owner == null) return;
        _owner.BackupNowSafe();
        Reload();
        _owner.RefreshBackupCard();
    }

    private void RestoreFromFile_Click(object sender, RoutedEventArgs e)
    {
        if (_owner == null) return;
        _owner.RestoreFromFileCore();
        Reload();
        _owner.RefreshBackupCard();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _svc.BackupDir;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        { FileName = dir, UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void RefreshView()
    {
        DgBackups.ItemsSource = null;
        DgBackups.ItemsSource = _rows;
        var empty = _rows.Count == 0;
        DgBackups.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        PnlEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    private static T? FindVisualChild<T>(DependencyObject parent, Func<T, bool> predicate)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && predicate(t)) return t;
            var found = FindVisualChild(child, predicate);
            if (found != null) return found;
        }
        return null;
    }
}
