using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using IDForge.Core.Data;
using IDForge.Dialogs;

namespace IDForge.Dialogs;

/// <summary>
/// Manage batches window (UX Pilot redesign): title bar + count pill + hint,
/// styled batch table (Current pill, status pills), empty state, footer
/// Delete / Rename… / Open / Close. Open / rename / delete per FIX 5.
/// </summary>
public partial class ManageBatchesWindow : Window
{
    private readonly CardStore _store;
    private readonly long _currentSessionId;
    private readonly Action<long> _onOpen;
    private readonly Action? _onCurrentRenamed;

    /// <summary>Test seams: replace the modal confirm/prompt dialogs.</summary>
    internal static Func<Window, string, string, string, string, bool>? ConfirmDeleteOverride;
    internal static Func<Window, string, string, string, string, string?>? NamePromptOverride;

    public ManageBatchesWindow(Window owner, CardStore store, long currentSessionId,
        Action<long> onOpen, Action? onCurrentRenamed = null)
    {
        InitializeComponent();
        Owner = owner;
        _store = store;
        _currentSessionId = currentSessionId;
        _onOpen = onOpen;
        _onCurrentRenamed = onCurrentRenamed;
        LstBatches.SelectionChanged += LstBatches_SelectionChanged;
        Loaded += (_, _) => Reload();
    }

    private bool _syncingSelectAll;

    private void LstBatches_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncSelectAllCheckBox();
        UpdateButtons();
    }

    private void SyncSelectAllCheckBox()
    {
        if (ChkSelectAll == null) return;
        _syncingSelectAll = true;
        try
        {
            var total = LstBatches.Items.Count;
            var sel = LstBatches.SelectedItems.Count;
            ChkSelectAll.IsChecked = sel == 0 ? false : sel == total ? true : null;
        }
        finally { _syncingSelectAll = false; }
    }

    private void ChkSelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingSelectAll || ChkSelectAll == null) return;
        if (ChkSelectAll.IsChecked == true) LstBatches.SelectAll();
        else LstBatches.SelectedItems.Clear();
    }

    internal sealed class Row
    {
        public required BatchSession Session { get; init; }
        public required bool IsCurrent { get; init; }
        public string DisplayName => Session.Name;
        public int RowCount => Session.RowCount;
        public string CreatedText => Session.CreatedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
        public string StatusText => Session.Status == "Open" ? "Open" : "Completed";
        public string StatusGlyph => Session.Status == "Open" ? "\uF111" : "\uF00C";
        public Brush StatusBg => Session.Status == "Open"
            ? new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE))
            : (Brush)new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
        public Brush StatusBorder => Session.Status == "Open"
            ? new SolidColorBrush(Color.FromRgb(0xBF, 0xDB, 0xFE))
            : (Brush)new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB));
        public Brush StatusFg => Session.Status == "Open"
            ? new SolidColorBrush(Color.FromRgb(0x25, 0x6C, 0xEB))
            : (Brush)new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63));
    }

    private void Reload()
    {
        List<BatchSession> sessions;
        try { sessions = _store.BatchSessionSummaries(); }
        catch { sessions = new(); }
        var rows = sessions.Select(s => new Row
        {
            Session = s, IsCurrent = s.Id == _currentSessionId
        }).ToList();
        LstBatches.ItemsSource = rows;
        TxtCount.Text = rows.Count.ToString();
        PnlEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtHint.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var has = LstBatches.SelectedItem is Row;
        BtnOpen.IsEnabled = has;
        BtnRename.IsEnabled = has;
        BtnDelete.IsEnabled = has;
    }

    private Row? Selected => LstBatches.SelectedItem as Row;

    private void BtnOpen_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void LstBatches_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Media.Visual v &&
            v is not System.Windows.Controls.Primitives.ScrollBar)
            OpenSelected();
    }

    private void OpenSelected()
    {
        if (Selected is { } r)
        {
            _onOpen(r.Session.Id);
            Close();
        }
    }

    private void BtnRename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } r) return;
        var name = NamePromptOverride?.Invoke(this, "Rename batch", "Rename batch",
                "Batch name:", r.Session.Name)
            ?? AppDialog.PromptText(this, "Rename batch", "Rename batch",
                "Batch name:", r.Session.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            _store.RenameBatchSession(r.Session.Id, name.Trim());
            if (r.Session.Id == _currentSessionId) _onCurrentRenamed?.Invoke();
            Reload();
        }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = LstBatches.SelectedItems.OfType<Row>().ToList();
        if (rows.Count == 0) return;
        var totalRows = rows.Sum(r => r.RowCount);
        var batchWord = rows.Count == 1 ? "batch" : "batches";
        var ok = ConfirmDeleteOverride?.Invoke(this, "Delete batches",
                $"Delete {rows.Count} {batchWord}?",
                $"This removes {totalRows} row(s) across {rows.Count} {batchWord}. This cannot be undone.",
                "Delete")
            ?? AppDialog.Confirm(this, "Delete batches",
                $"Delete {rows.Count} {batchWord}?",
                $"This removes {totalRows} row(s) across {rows.Count} {batchWord}. This cannot be undone.",
                "Delete", destructive: true);
        if (!ok) return;
        try
        {
            _store.DeleteBatchSessions(rows.Select(r => r.Session.Id).ToList());
            Reload();
        }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
