using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IDForge.Core.Data;
using IDForge.Dialogs;

namespace IDForge.Dialogs;

/// <summary>
/// FIX 5 — full list of saved batches. The header dropdown only shows the
/// most recent few; this window lists every session (virtualized grid),
/// marks the current batch, and supports open / rename / delete.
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
        Loaded += (_, _) => Reload();
    }

    internal sealed class Row
    {
        public required BatchSession Session { get; init; }
        public required bool IsCurrent { get; init; }
        public string DisplayName =>
            IsCurrent ? Session.Name + "  (current)" : Session.Name;
        public int RowCount => Session.RowCount;
        public string CreatedText => Session.CreatedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
        public string StatusText => Session.Status == "Open" ? "Open" : "Completed";
    }

    private void Reload()
    {
        List<BatchSession> sessions;
        try { sessions = _store.BatchSessionSummaries(); }
        catch { sessions = new(); }
        DgBatches.ItemsSource = sessions.Select(s => new Row
        {
            Session = s, IsCurrent = s.Id == _currentSessionId
        }).ToList();
    }

    private Row? Selected => DgBatches.SelectedItem as Row;

    private void BtnOpen_Click(object sender, RoutedEventArgs e) => OpenSelected();

    private void DgBatches_MouseDoubleClick(object sender, MouseButtonEventArgs e)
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
        if (Selected is not { } r) return;
        var ok = ConfirmDeleteOverride?.Invoke(this, "Delete batch",
                $"Delete \"{r.Session.Name}\" and its {r.Session.RowCount} row(s)?",
                "This cannot be undone.", "Delete")
            ?? AppDialog.Confirm(this, "Delete batch",
                $"Delete \"{r.Session.Name}\" and its {r.Session.RowCount} row(s)?",
                "This cannot be undone.", "Delete", destructive: true);
        if (!ok) return;
        try
        {
            _store.DeleteBatchSession(r.Session.Id);
            Reload();
        }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
