using System.Windows;
using System.Windows.Controls;
using IDForge.Core.Data;

namespace IDForge.Dialogs;

/// <summary>
/// Deleted records window (records parity plan §5.2, D14): lists soft-deleted
/// employees with Restore / Delete permanently row actions. The 30-day purge
/// still runs at startup; this window only manages the list.
/// </summary>
public partial class DeletedRecordsWindow : Window
{
    private readonly CardService _svc;
    private readonly List<DeletedRow> _rows = new();

    public sealed class DeletedRow
    {
        public required Employee Emp { get; init; }
        public string Name => Emp.Name;
        public string Uid => Emp.Uid;
        public string DeletedOnText => Emp.DeletedAt?.LocalDateTime.ToString("dd/MM/yyyy") ?? "-";
        public int DaysLeft { get; init; }
    }

    public DeletedRecordsWindow(CardService svc)
    {
        InitializeComponent();
        _svc = svc;
        Reload();
    }

    private void Reload()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _rows.Clear();
        foreach (var emp in _svc.Store.DeletedEmployees())
        {
            var deleted = emp.DeletedAt?.LocalDateTime.Date;
            var daysLeft = deleted == null ? 30
                : Math.Max(0, 30 - (today.DayNumber - DateOnly.FromDateTime(deleted.Value).DayNumber));
            _rows.Add(new DeletedRow { Emp = emp, DaysLeft = daysLeft });
        }
        DgDeleted.ItemsSource = null;
        DgDeleted.ItemsSource = _rows;
        TxtHeading.Text = $"Deleted records ({_rows.Count})";
        TxtEmpty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DgDeleted.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DeletedRow row) return;
        try
        {
            _svc.Store.RestoreEmployee(row.Emp.Id);
            _svc.Store.LogAudit(row.Emp.Id, "restore", $"Restored {row.Emp.Name} ({row.Emp.Uid})");
        }
        catch (Exception ex)
        {
            AppDialog.Error(this, "Deleted records", "Restore failed", ex.Message);
            return;
        }
        _rows.Remove(row);
        RefreshView();
    }

    private void Purge_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DeletedRow row) return;
        var ok = AppDialog.Confirm(this, "Remove for good",
            Messages.PurgeRecordHeading(row.Emp.Name),
            Messages.PurgeRecordBody(row.Emp.Uid), "Remove for good",
            destructive: true);
        if (!ok) return;
        try
        {
            _svc.Store.PurgeEmployee(row.Emp.Id);
            _svc.Store.LogAudit(row.Emp.Id, "purge", $"Permanently removed {row.Emp.Name} ({row.Emp.Uid})");
        }
        catch (Exception ex)
        {
            AppDialog.Error(this, "Deleted records", "Remove failed", ex.Message);
            return;
        }
        _rows.Remove(row);
        RefreshView();
    }

    private void RefreshView()
    {
        DgDeleted.ItemsSource = null;
        DgDeleted.ItemsSource = _rows;
        TxtHeading.Text = $"Deleted records ({_rows.Count})";
        TxtEmpty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DgDeleted.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
