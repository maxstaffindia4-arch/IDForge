using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IDForge.Core;
using IDForge.Core.Batch;
using IDForge.Core.Data;
using IDForge.Core.Photo;
using Uid = IDForge.Core.Uid;
using Microsoft.Win32;
using SkiaSharp;

namespace IDForge;

/// <summary>
/// Batch Review popup (REVIEW_VISUAL_PARITY_PLAN rev 3): header with batch
/// name + progress + Issue batch gate, searchable/filterable row list,
/// card preview with state banner, always-visible details panel, footer
/// actions. Edits auto-save through the owner's PersistBatchRow debounce.
/// </summary>
public partial class ReviewWindow : Window
{
    private readonly MainWindow _owner;
    private readonly ObservableCollection<BatchRow> _rows;
    private readonly ListCollectionView _view;
    private BatchRow? _current;
    private bool _loading;
    private bool _batchIssuing;
    private string _rowError = "";

    // preview debounce + stale-render guard + photo lock (same pattern as MainWindow)
    private readonly DispatcherTimer _previewDebounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _persistDebounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _previewRequest;
    private readonly object _photoLock = new();

    // card preview zoom (fit * user factor)
    private double _zoomFactor = 1.0;
    private int _lastCardW, _lastCardH;

    public ReviewWindow(MainWindow owner, ObservableCollection<BatchRow> rows, BatchRow? startAt = null)
    {
        InitializeComponent();
        _owner = owner;
        _rows = rows;

        // Window size: remembered bounds, else 90% of work area centred on the
        // owner; below 1280x800 it opens maximised. Minimum 860x620.
        var wa = SystemParameters.WorkArea;
        var saved = AppSettings.ReviewBounds;
        if (saved is { } b && b.Width >= MinWidth && b.Height >= MinHeight
            && wa.Left <= b.Left && b.Left + b.Width <= wa.Right + 1
            && wa.Top <= b.Top && b.Top + b.Height <= wa.Bottom + 1)
        {
            Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height;
        }
        else if (wa.Width < 1280 || wa.Height < 800)
        {
            WindowState = WindowState.Maximized;
        }
        else
        {
            Width = wa.Width * 0.9;
            Height = wa.Height * 0.9;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        Title = $"IDForge — Review: {owner.BatchDisplayNameForReview}";
        TxtBatchName.Text = owner.BatchDisplayNameForReview;

        // 1-based row numbers for the "#n" labels (position in the batch).
        for (var i = 0; i < rows.Count; i++) rows[i].RowNumber = i + 1;

        _view = new ListCollectionView(rows);
        _view.Filter = FilterRow;
        LstRows.ItemsSource = _view;
        _previewDebounce.Tick += (_, _) => { _previewDebounce.Stop(); _ = UpdatePreviewAsync(); };
        _persistDebounce.Tick += (_, _) =>
        {
            _persistDebounce.Stop();
            if (_current != null) _owner.PersistBatchRow(_current);
        };
        PosPanel.NudgeRequested += PosPanel_Nudge;
        PosPanel.OffsetCommitted += PosPanel_Offset;
        PosPanel.ZoomChanged += PosPanel_Zoom;
        PosPanel.ResetRequested += PosPanel_Reset;
        PosPanel.BgModeChanged += PosPanel_BgMode;

        CmbFilter.SelectedIndex = 0;
        CmbBlood.SelectedIndex = -1; // set per row
        DpPrintDate.SelectedDate = Validity.TodayInDhaka().ToDateTime(TimeOnly.MinValue);
        UpdateSearchPlaceholder();

        Loaded += (_, _) => ApplyLayout(ActualWidth);
        SizeChanged += (_, _) => ApplyLayout(ActualWidth);
        PreviewScroll.SizeChanged += (_, _) => { if (_zoomFactor == 1.0) ApplyCardSize(); };

        UpdateProgress();
        UpdateIssueBatchButton();
        SetTab(details: true);
        _owner.RefreshBatchThumbsPublic();

        var firstActionable = rows.ToList().FindIndex(r =>
            MainWindow.BatchRowHasContent(r) && !r.Approved && r.Status is not ("Issued" or "Skipped"));
        var idx = startAt != null ? rows.IndexOf(startAt)
            : firstActionable >= 0 ? firstActionable
            : rows.Count > 0 ? 0 : -1;
        if (idx >= 0) SelectRow(rows[idx]);
        else { TxtStatusHead.Text = "No rows"; TxtStatusDetail.Text = "Add rows in Batch first."; }
        UpdateCaption();
    }

    internal BatchRow? CurrentForTest => _current;

    /// <summary>Test seams: progress counts, bar segments, issue-batch state.</summary>
    private int[] _progressCounts = new int[6];
    internal int[] ProgressCountsForTest => (int[])_progressCounts.Clone();
    internal (ColumnDefinition Approved, ColumnDefinition Ready, ColumnDefinition Attention,
        ColumnDefinition Processing, ColumnDefinition Draft) ProgressSegmentsForTest
        => (SegApproved, SegReady, SegAttention, SegProcessing, SegDraft);
    internal (bool Enabled, string Label, string LockText) IssueBatchStateForTest
        => (BtnIssueBatch.IsEnabled, TxtIssueBatchLabel.Text, TxtLock.Text);
    internal void ApproveNextForTest() => ApproveNext_Click(this, new RoutedEventArgs());
    internal void SkipForTest() => Skip_Click(this, new RoutedEventArgs());
    internal void UnapproveForTest() => Unapprove_Click(this, new RoutedEventArgs());
    internal void IssueBatchForTest() => IssueBatch_Click(this, new RoutedEventArgs());

    /// <summary>Test seams: drive the nudge path and preview render directly.</summary>
    internal void NudgeForTest(int dx, int dy) => PosPanel_Nudge(dx, dy);
    internal Task UpdatePreviewForTest() => UpdatePreviewAsync();
    internal void SelectFirstForTest() { if (_view.Cast<BatchRow>().Any()) SelectRow(_view.Cast<BatchRow>().First()); }

    // ---------------- responsive columns (R19) ----------------

    private void ApplyLayout(double width)
    {
        bool wide = width >= 1280;
        ColList.Width = new GridLength(wide ? 272 : 232);
        ColDetails.Width = new GridLength(wide ? 340 : 300);
    }

    // ---------------- filtering: search + Show dropdown (R12) ----------------

    private bool FilterRow(object obj)
    {
        if (obj is not BatchRow r) return false;
        var s = TxtSearch?.Text?.Trim();
        if (!string.IsNullOrEmpty(s)
            && r.Name?.Contains(s, StringComparison.OrdinalIgnoreCase) != true
            && r.Uid?.Contains(s, StringComparison.OrdinalIgnoreCase) != true
            && !(Core.Uid.Normalize(r.Uid)?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false))
            return false;
        return CmbFilter?.SelectedIndex switch
        {
            // Not yet approved: everything still needing a decision.
            1 => r.ReviewState is "ReadyToReview" or "Reissue" or "ReplaceOnIssue" or "NeedsAttention" or "Processing" or "Draft",
            2 => r.ReviewState == "NeedsAttention",
            3 => r.ReviewState is "ReadyToReview" or "Reissue" or "ReplaceOnIssue",
            4 => r.ReviewState == "Approved",
            5 => r.ReviewState == "Issued",
            _ => true
        };
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_view == null || CmbFilter == null) return;   // fires during InitializeComponent
        RefreshView();
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSearchPlaceholder();
        RefreshView();
    }

    // Search box is a single control: the outer border carries the focus ring,
    // the inner TextBox is chromeless. Placeholder shows only when empty+unfocused.
    private void TxtSearch_GotFocus(object sender, RoutedEventArgs e)
    {
        BrdSearch.BorderBrush = (Brush)FindResource("FocusRingBrush");
        UpdateSearchPlaceholder();
    }

    private void TxtSearch_LostFocus(object sender, RoutedEventArgs e)
    {
        BrdSearch.BorderBrush = (Brush)FindResource("InputBrush");
        UpdateSearchPlaceholder();
    }

    private void UpdateSearchPlaceholder()
    {
        if (TxtSearchPlaceholder == null || TxtSearch == null) return;
        TxtSearchPlaceholder.Visibility =
            string.IsNullOrEmpty(TxtSearch.Text) && !TxtSearch.IsKeyboardFocused
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshView()
    {
        try
        {
            _view.Refresh();
            UpdateShowing();
            if (_current != null && !_view.Contains(_current))
            {
                var first = _view.Cast<BatchRow>().FirstOrDefault();
                if (first != null) SelectRow(first);
                else ClearCurrent();
            }
            UpdateCaption();
        }
        catch (Exception ex) { App.LogCrash(ex); }
    }

    private void ClearCurrent()
    {
        _current = null;
        ImgPreview.Source = null;
        TxtPreviewHint.Visibility = Visibility.Visible;
        TxtCaption.Text = "";
        UpdateStatusBlock(null);
        UpdateActionButtons();
    }

    private void UpdateShowing()
    {
        var filtered = CmbFilter?.SelectedIndex > 0;
        var searched = !string.IsNullOrWhiteSpace(TxtSearch?.Text);
        if (!filtered && !searched)
        {
            TxtShowing.Visibility = Visibility.Collapsed;
            return;
        }
        var visible = _view.Cast<BatchRow>().Count(MainWindow.BatchRowHasContent);
        TxtShowing.Text = $"Showing {visible} of {_rows.Count(r => MainWindow.BatchRowHasContent(r))} cards";
        TxtShowing.Visibility = Visibility.Visible;
    }

    // ---------------- header: progress + Issue batch gate (§7, R6/R7) ----------------

    private void UpdateProgress()
    {
        var content = _rows.Where(MainWindow.BatchRowHasContent).ToList();
        int approved = 0, ready = 0, attention = 0, processing = 0, draft = 0, skipped = 0;
        foreach (var r in content)
        {
            switch (r.ReviewState)
            {
                case "Approved": case "Issued": approved++; break;
                case "ReadyToReview": case "Reissue": case "ReplaceOnIssue": ready++; break;
                case "NeedsAttention": attention++; break;
                case "Processing": processing++; break;
                case "Skipped": skipped++; break;
                default: draft++; break;
            }
        }
        var total = approved + ready + attention + processing + draft;
        _progressCounts = new[] { approved, ready, attention, processing, draft, skipped };
        TxtProgressHead.Text = $"{approved} of {total} approved";
        var parts = new List<string>
        {
            $"{ready} to review", $"{attention} need attention",
            $"{processing} processing", $"{draft} draft"
        };
        if (skipped > 0) parts.Add($"{skipped} skipped");
        TxtProgressRest.Text = string.Join("  ·  ", parts);
        SegApproved.Width = new GridLength(approved, GridUnitType.Star);
        SegReady.Width = new GridLength(ready, GridUnitType.Star);
        SegAttention.Width = new GridLength(attention, GridUnitType.Star);
        SegProcessing.Width = new GridLength(processing, GridUnitType.Star);
        SegDraft.Width = new GridLength(draft, GridUnitType.Star);
        UpdateIssueBatchButton();
    }

    private void UpdateIssueBatchButton()
    {
        if (BtnIssueBatch == null) return;
        var targets = _rows.Count(r => MainWindow.BatchRowHasContent(r) && r.Approved
            && r.ReviewState != "NeedsAttention"
            && r.Status is not ("Issued" or "Skipped"));
        var pending = _rows.Count(r => MainWindow.BatchRowHasContent(r)
            && r.Status is not ("Issued" or "Skipped") && !r.Approved);
        var needsAttention = _rows.Count(r => MainWindow.BatchRowHasContent(r)
            && r.ReviewState == "NeedsAttention" && r.Status is not ("Issued" or "Skipped"));
        BtnIssueBatch.IsEnabled = !_batchIssuing && pending == 0 && targets > 0 && needsAttention == 0;
        TxtIssueBatchLabel.Text = $"Issue batch ({targets})";
        TxtLock.Text = needsAttention > 0
            ? $"{needsAttention} row{(needsAttention == 1 ? "" : "s")} need attention — re-issue or skip first"
            : pending > 0 ? $"Approve or skip {pending} more to unlock" : "";
        TxtLock.Visibility = (needsAttention > 0 || pending > 0) && !_batchIssuing ? Visibility.Visible : Visibility.Collapsed;
        BtnIssueBatch.ToolTip = BtnIssueBatch.IsEnabled
            ? $"Issue the {targets} approved card{(targets == 1 ? "" : "s")} in one batch (Ctrl+Shift+I)"
            : _batchIssuing ? "Issuing approved cards…"
            : needsAttention > 0 ? $"{needsAttention} row{(needsAttention == 1 ? "" : "s")} need attention — re-issue or skip first"
            : pending > 0 ? $"Approve or skip {pending} more to unlock"
            : "No approved cards to issue";
    }

    private async void IssueBatch_Click(object sender, RoutedEventArgs e)
    {
        if (_batchIssuing) return;
        _batchIssuing = true;
        UpdateIssueBatchButton();
        try { await _owner.IssueApprovedRowsAsync(this); }
        catch (Exception ex) { App.LogCrash(ex); }
        finally
        {
            _batchIssuing = false;
            _owner.RefreshBatchThumbsPublic();
            _view.Refresh();
            UpdateProgress();
            UpdateIssueBatchButton();
            UpdateStatusBlock(_current);
            UpdateActionButtons();
            if (_current != null) UpdateBanner(_current);
        }
    }

    // ---------------- row navigation ----------------

    private void SelectRow(BatchRow row)
    {
        try { SelectRowCore(row); }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            TxtStatus.Text = $"Could not load row: {ex.Message}";
        }
    }

    private void SelectRowCore(BatchRow row)
    {
        if (_current != null && !ReferenceEquals(_current, row))
        {
            _owner.PersistBatchRow(_current);   // save outgoing row as-is
            if (_current.Status == "Processing") { /* photo job owns its own status */ }
        }
        _current = row;
        _loading = true;
        try
        {
            LstRows.SelectedItem = row;
            TxtName.Text = row.Name;
            TxtUid.Text = row.Uid;
            CmbBlood.SelectedItem = row.Blood;
            // Options come from CardOptions; a retired stored value is appended
            // so the row keeps its old label instead of showing blank.
            CmbPosition.ItemsSource = CardOptions.PositionOptionsFor(row.Position);
            CmbPosition.SelectedItem = row.Position;
            CmbContract.ItemsSource = CardOptions.ContractOptionsFor(row.Contract);
            CmbContract.SelectedItem = row.Contract;
            if (DateOnly.TryParse(row.PrintDateText, out var pd))
                DpPrintDate.SelectedDate = pd.ToDateTime(TimeOnly.MinValue);
            TxtPhoto.Text = row.PhotoPath ?? "";
            PosPanel.SetBgMode(row.BgMode);
            SyncPanelFromRow();
            ValidateRowInline();
            TxtStatus.Text = "";
            UpdateValidity();
            UpdateBanner(row);
            UpdateStatusBlock(row);
            UpdateActionButtons();
            UpdateHistory();
            UpdatePrintEdgesVisibility();
        }
        finally { _loading = false; }
        _ = EnsureRowPhotoAsync(row);
    }

    /// <summary>Pushes the row's transform into the shared position panel.</summary>
    private void SyncPanelFromRow()
    {
        if (_current == null) return;
        PosPanel.SetState(_current.Zoom, _current.OffsetX, _current.OffsetY);
        PosPanel.IsEnabled = _current.Cutout != null;
    }

    /// <summary>Shared tail for every panel change: write to the row, re-render, persist.</summary>
    private void PhotoAdjusted()
    {
        if (_current?.Cutout == null || _current.AutoTransform == null) return;
        lock (_photoLock) { Recompose(_current); }
        SchedulePreview();
        SchedulePersist();
        UpdateBanner(_current);
        UpdateStatusBlock(_current);
    }

    private void Row_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is BatchRow r && !ReferenceEquals(r, _current))
            SelectRow(r);
    }

    private void Row_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Double-click only selects the row. Approving/issuing is via the
        // footer buttons or keyboard shortcuts.
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int dir)
    {
        var list = _view.Cast<BatchRow>().ToList();
        if (list.Count == 0 || _current == null) return;
        var i = list.IndexOf(_current);
        var j = i + dir;
        if (j < 0 || j >= list.Count) return;
        SelectRow(list[j]);
    }

    /// <summary>Next row that still needs a decision (not approved, not
    /// issued, not skipped), searching forward then wrapping. Returns false
    /// when none exists — the selection then stays put (R3/R5).</summary>
    private bool MoveToNextActionable()
    {
        var list = _view.Cast<BatchRow>().ToList();
        if (list.Count == 0 || _current == null) return false;
        var i = list.IndexOf(_current);
        for (var k = 1; k <= list.Count; k++)
        {
            var r = list[(i + k) % list.Count];
            if (MainWindow.BatchRowHasContent(r) && !r.Approved && r.Status is not ("Issued" or "Skipped"))
            {
                SelectRow(r);
                return true;
            }
        }
        return false;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (ctrl && shift && e.Key == Key.I) { IssueBatch_Click(this, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.Enter) { ApproveNext_Click(this, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.I) { IssueThis_Click(this, e); e.Handled = true; }
        else if (alt && e.Key == Key.Left) { Prev_Click(this, e); e.Handled = true; }
        else if (alt && e.Key == Key.Right) { Next_Click(this, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.F) { TxtSearch.Focus(); TxtSearch.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F1)
        {
            new IDForge.Dialogs.HelpWindow { Owner = this }.ShowDialog();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape) { LstRows.Focus(); e.Handled = true; }
    }

    private bool _closed;

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _previewDebounce.Stop();
        if (_current != null) _owner.PersistBatchRow(_current);
        if (WindowState == WindowState.Normal)
            AppSettings.ReviewBounds = (Left, Top, Width, Height);
        base.OnClosed(e);
    }

    // ---------------- field <-> row sync ----------------

    private void SchedulePersist()
    {
        _persistDebounce.Stop();
        _persistDebounce.Start();
    }

    private void Field_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) OnFieldEdited(); }
    private void Field_Changed(object sender, TextChangedEventArgs e) { if (!_loading) OnFieldEdited(); }
    private void Field_Changed(object sender, RoutedEventArgs e) { if (!_loading) OnFieldEdited(); }

    private void OnFieldEdited()
    {
        SyncFormToRow();
        ValidateRowInline();
        SchedulePreview();
        SchedulePersist();
        if (_current != null)
        {
            UpdateValidity();
            UpdateBanner(_current);
            UpdateStatusBlock(_current);
            UpdateActionButtons();
            _owner.UpdateBatchSummary();
        }
    }

    private void SyncFormToRow()
    {
        if (_current == null) return;
        _current.Name = TxtName.Text.Trim();
        _current.Uid = Core.Uid.Normalize(TxtUid.Text) ?? TxtUid.Text.Trim();
        _current.Blood = CmbBlood.SelectedItem as string ?? "N/A";
        _current.Position = CmbPosition.SelectedItem as string ?? "";
        _current.Contract = CmbContract.SelectedItem as string
            ?? CardOptions.Rules.FirstOrDefault()?.Label ?? "Permanent";
        _current.PrintDateText = DpPrintDate.SelectedDate is DateTime dt
            ? DateOnly.FromDateTime(dt).ToString("yyyy-MM-dd")
            : Validity.TodayInDhaka().ToString("yyyy-MM-dd");
    }

    /// <summary>Rewrites pasted "UID20250318"/"ID. 20250318" to bare digits on focus loss.</summary>
    private void Uid_LostFocus(object sender, RoutedEventArgs e)
    {
        var n = Core.Uid.Normalize(TxtUid.Text);
        if (n != null && n != TxtUid.Text.Trim()) TxtUid.Text = n;
    }

    private void ValidateRowInline()
    {
        if (_current == null) { _rowError = ""; return; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _rows)
            if (!ReferenceEquals(r, _current) && Core.Uid.Normalize(r.Uid) is { } nu) seen.Add(nu);
        var err = BatchValidator.Validate(
            new BatchRowData(_current.Uid, _current.Name, _current.Blood, _current.Position,
                _current.Contract, _current.PrintDateText, _current.PhotoPath),
            seen, uid => _owner.Svc.Store.FindEmployeeByUid(uid) != null,
            checkPhoto: false); // photo presence checked separately below
        _rowError = err ?? "";
        ErrName.Text = err is "name required" or "UID required" ? err : "";
        ErrUid.Text = err switch
        {
            "UID must be 4-15 letters or digits" => "Letters or digits, 4-15 characters.",
            "UID already exists" or "duplicate UID in batch" => err,
            _ => ""
        };
        ErrPosition.Text = err == "bad position" ? "Select one of the listed positions." : "";
        ErrPrintDate.Text = err == "bad print date" ? "Invalid date." : "";
        if (_current.PhotoPath == null || !File.Exists(_current.PhotoPath))
            TxtPhotoStatus.Text = "Photo missing — use Replace.";
        else if (string.IsNullOrEmpty(TxtPhotoStatus.Text))
            TxtPhotoStatus.Text = "";
    }

    private void UpdateValidity()
    {
        if (_current == null) { TxtValidity.Text = ""; return; }
        var until = Validity.CalculateValidUntil(_current.PrintDate, _current.Contract);
        TxtValidity.Text = $"{Validity.FormatValidity(until)} · {_current.Contract} card";
    }

    // ---------------- banner / caption / status block (§4, §5) ----------------

    private void UpdateBanner(BatchRow? row)
    {
        if (row == null) { RunBannerLead.Text = ""; RunBannerText.Text = ""; return; }
        var state = row.ReviewState;
        switch (state)
        {
            case "Draft":
                RunBannerLead.Text = "Draft. ";
                RunBannerText.Text = "Fill in the name, ID and photo to continue.";
                break;
            case "NeedsAttention":
                RunBannerLead.Text = "Needs attention. ";
                var err = _rowError;
                if (string.IsNullOrEmpty(err)) err = row.Error;
                if (string.IsNullOrEmpty(err)) err = "Check the highlighted fields.";
                RunBannerText.Text = $"{err.TrimEnd('.')} . Fix it before approving.".Replace(" .", ".");
                break;
            case "Processing":
                RunBannerLead.Text = "Processing. ";
                RunBannerText.Text = "Photo is being prepared. The card will update when it is ready.";
                break;
            case "Approved":
                RunBannerLead.Text = "Approved. ";
                RunBannerText.Text = "It will be issued with the batch, or issue this card now.";
                break;
            case "Issued":
                RunBannerLead.Text = "Issued. ";
                RunBannerText.Text = IssuedBannerText(row);
                break;
            case "Reissue":
                RunBannerLead.Text = "Re-issue. ";
                RunBannerText.Text = ReissueBannerText(row);
                break;
            case "Skipped":
                RunBannerLead.Text = "Skipped. ";
                RunBannerText.Text = "This card is skipped for now — use Include again to bring it back.";
                break;
            default: // ReadyToReview
                RunBannerLead.Text = "Ready to review. ";
                RunBannerText.Text = "Check the name, ID, photo and background, then press Approve & next.";
                break;
        }
    }

    private string IssuedBannerText(BatchRow row)
    {
        var (date, ver) = IssueInfo(row);
        return ver > 0 ? $"Issued on {date}. Version {ver}." : $"Issued on {date}.";
    }

    private string ReissueBannerText(BatchRow row)
    {
        var (date, ver) = IssueInfo(row);
        var next = ver + 1;
        return $"Card issued on {date} with ID {row.Uid}. Issuing again creates version {next}.";
    }

    /// <summary>Last issue date + version for the row's employee, from the store.</summary>
    private (string Date, int Version) IssueInfo(BatchRow row)
    {
        try
        {
            var uid = Core.Uid.Normalize(row.Uid);
            if (uid == null) return ("—", 0);
            var emp = _owner.Svc.Store.FindEmployeeByUid(uid);
            if (emp == null) return ("—", 0);
            var issues = _owner.Svc.Store.IssuesForEmployee(emp.Id);
            var last = issues.OrderByDescending(i => i.IssuedAt).FirstOrDefault();
            if (last == null) return ("—", 0);
            return (last.IssuedAt.ToLocalTime().ToString("dd/MM/yyyy"), last.Version);
        }
        catch { return ("—", 0); }
    }

    private void UpdateCaption()
    {
        var list = _view.Cast<BatchRow>().ToList();
        var i = _current == null ? -1 : list.IndexOf(_current);
        if (i < 0) { TxtCaption.Text = ""; return; }
        var s = $"Card {i + 1} of {list.Count}";
        if (PreviewScroll.IsKeyboardFocusWithin) s += "  ·  Arrow keys move the photo";
        TxtCaption.Text = s;
    }

    private void PreviewScroll_GotFocus(object sender, RoutedEventArgs e) => UpdateCaption();
    private void PreviewScroll_LostFocus(object sender, RoutedEventArgs e) => UpdateCaption();

    private void PreviewScroll_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_current?.Cutout == null) return;
        switch (e.Key)
        {
            case Key.Left: PosPanel_Nudge(-1, 0); e.Handled = true; break;
            case Key.Right: PosPanel_Nudge(1, 0); e.Handled = true; break;
            case Key.Up: PosPanel_Nudge(0, -1); e.Handled = true; break;
            case Key.Down: PosPanel_Nudge(0, 1); e.Handled = true; break;
        }
    }

    private void UpdateStatusBlock(BatchRow? row)
    {
        if (row == null)
        {
            TxtStatusHead.Text = ""; TxtStatusDetail.Text = "";
            BtnUnapprove.Visibility = Visibility.Collapsed;
            BtnApproveInline.Visibility = Visibility.Collapsed;
            return;
        }
        var state = row.ReviewState;
        switch (state)
        {
            case "Draft":
                TxtStatusHead.Text = "Draft";
                TxtStatusDetail.Text = "Fill in the name, ID and photo to continue.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            case "NeedsAttention":
                TxtStatusHead.Text = "Needs attention";
                TxtStatusDetail.Text = row.ReviewErrorText.Length > 0 ? row.ReviewErrorText
                    : (_rowError.Length > 0 ? _rowError : (row.Error.Length > 0 ? row.Error : "Check the highlighted fields."));
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            case "ReplaceOnIssue":
                TxtStatusHead.Text = "Replace on issue";
                TxtStatusDetail.Text = "Your details will replace the saved record when the batch is issued.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Visible;
                break;
            case "Processing":
                TxtStatusHead.Text = "Processing";
                TxtStatusDetail.Text = "Photo is being prepared. The card will update when it is ready.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            case "Approved":
                TxtStatusHead.Text = "Approved";
                TxtStatusDetail.Text = "It will be issued with the batch.";
                BtnUnapprove.Visibility = Visibility.Visible;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            case "Issued":
                TxtStatusHead.Text = "Issued";
                TxtStatusDetail.Text = IssuedBannerText(row);
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            case "Reissue":
                TxtStatusHead.Text = "Re-issue";
                TxtStatusDetail.Text = "This ID already has a card — issuing again creates a new version.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Visible;
                break;
            case "Skipped":
                TxtStatusHead.Text = "Skipped";
                TxtStatusDetail.Text = "Skipped for now — press Include again to bring it back.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Collapsed;
                break;
            default: // ReadyToReview
                TxtStatusHead.Text = "Not approved yet";
                TxtStatusDetail.Text = "Check the name, ID, photo and background, then approve or issue.";
                BtnUnapprove.Visibility = Visibility.Collapsed;
                BtnApproveInline.Visibility = Visibility.Visible;
                break;
        }
    }

    private void UpdateActionButtons()
    {
        if (_current == null)
        {
            BtnIssueThis.IsEnabled = false;
            BtnApproveNext.IsEnabled = false;
            return;
        }
        var row = _current;
        // Unresolved UID conflicts block approval but keep Re-issue card enabled.
        var conflictBlock = row.UidConflict.Length > 0 && row.CardType != "Replace on issue";
        var canAct = row.Status != "Processing" && !row.ReviewHasError;
        BtnIssueThis.IsEnabled = row.Status != "Processing" && (canAct || conflictBlock || row.CardTypeIsReplace);
        BtnApproveNext.IsEnabled = canAct;
        var isReissue = row.CardType == "Re-issue" || row.CardTypeIsReplace
            || (Core.Uid.Normalize(row.Uid) is { } nu && nu.Length > 0
                && _owner.Svc.Store.FindEmployeeByUid(nu) != null);
        TxtIssueThisLabel.Text = isReissue ? "Re-issue card" : "Issue this card only";
        BtnSkip.Content = row.Status == "Skipped" ? "Include again" : "Skip for now";
        var reason = row.Status == "Processing" ? "Photo is still processing."
            : conflictBlock ? "Re-issue or skip this card first."
            : row.ReviewHasError ? row.ReviewErrorText
            : "";
        BtnIssueThis.ToolTip = BtnIssueThis.IsEnabled
            ? (isReissue ? "Re-issue this card (Ctrl+I)" : "Issue only this card (Ctrl+I)")
            : reason;
        BtnApproveNext.ToolTip = canAct ? "Approve this card and move to the next (Ctrl+Enter)" : reason;
    }

    // ---------------- photo ----------------

    private async Task EnsureRowPhotoAsync(BatchRow row)
    {
        try { await EnsureRowPhotoCoreAsync(row); }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            TxtPhotoStatus.Text = $"Photo error: {ex.Message}";
        }
    }

    private async Task EnsureRowPhotoCoreAsync(BatchRow row)
    {
        if (row.Cutout != null) { lock (_photoLock) { Recompose(row); } SchedulePreview(); return; }
        if (row.CutoutPath != null && File.Exists(row.CutoutPath))
        {
            var bmp = SKBitmap.Decode(row.CutoutPath);
            if (bmp != null)
            {
                lock (_photoLock)
                {
                    row.Cutout?.Dispose();
                    row.Cutout = bmp;
                    row.AutoTransform = new WindowTransform(
                        (float)row.AutoScale, (float)row.AutoOffsetX, (float)row.AutoOffsetY);
                    Recompose(row);
                }
                PosPanel.IsEnabled = true;
                SchedulePreview();
                return;
            }
        }
        if (!string.IsNullOrWhiteSpace(row.PhotoPath) && File.Exists(row.PhotoPath)
            && (row.Status == "NeedsReview" || row.Status == "Failed" || row.Status == "Draft"))
        {
            await ProcessRowPhotoAsync(row, keepNudge: true);
        }
        else if (string.IsNullOrWhiteSpace(row.PhotoPath))
        {
            TxtPhotoStatus.Text = "Row has no photo. Add a photo before review.";
            PosPanel.IsEnabled = false;
            SchedulePreview();
        }
        else
        {
            PosPanel.IsEnabled = row.Cutout != null;
            SchedulePreview();
        }
    }

    private void Recompose(BatchRow row)
    {
        if (row.Cutout == null || row.AutoTransform == null) return;
        var t = new WindowTransform(
            row.AutoTransform.Scale * (float)row.Zoom,
            row.AutoTransform.OffsetX + (float)row.OffsetX,
            row.AutoTransform.OffsetY + (float)row.OffsetY);
        row.WindowImage?.Dispose();
        row.WindowImage = CardService.ComposeWindow(row.Cutout, t);
    }

    private async void BrowsePhoto_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var dlg = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png", Title = "Select staff photo" };
        if (dlg.ShowDialog() != true) return;
        _current.PhotoPath = dlg.FileName;
        TxtPhoto.Text = dlg.FileName;
        await ProcessRowPhotoAsync(_current, keepNudge: false);
    }

    private void PosPanel_Nudge(int dx, int dy)
    {
        if (_current == null) return;
        _current.OffsetX = Math.Clamp(_current.OffsetX + dx, -320, 320);
        _current.OffsetY = Math.Clamp(_current.OffsetY + dy, -400, 400);
        PosPanel.SetState(_current.Zoom, _current.OffsetX, _current.OffsetY);
        PhotoAdjusted();
    }

    private void PosPanel_Offset(double x, double y)
    {
        if (_current == null) return;
        _current.OffsetX = Math.Clamp(x, -320, 320);
        _current.OffsetY = Math.Clamp(y, -400, 400);
        PosPanel.SetState(_current.Zoom, _current.OffsetX, _current.OffsetY);
        PhotoAdjusted();
    }

    private void PosPanel_Zoom(double z)
    {
        if (_current == null) return;
        _current.Zoom = Math.Clamp(z, 0.4, 3.0);
        PosPanel.SetState(_current.Zoom, _current.OffsetX, _current.OffsetY);
        PhotoAdjusted();
    }

    private void PosPanel_Reset()
    {
        if (_current == null) return;
        _current.Zoom = 1; _current.OffsetX = 0; _current.OffsetY = 0;
        PosPanel.SetState(1, 0, 0);
        PhotoAdjusted();
    }

    private void PosPanel_BgMode(string tag)
    {
        if (_loading || _current == null) return;
        _current.BgMode = tag;   // recorded even without a photo; reprocess needs one
        if (_current.PhotoPath == null) return;
        _ = ProcessRowPhotoAsync(_current, keepNudge: true);
    }

    private async Task ProcessRowPhotoAsync(BatchRow row, bool keepNudge)
    {
        if (row.PhotoPath == null) return;
        float kZ = (float)row.Zoom, kX = (float)row.OffsetX, kY = (float)row.OffsetY;
        var mode = row.BgMode switch { "Model" => BgMode.Model, "Keep" => BgMode.Keep, _ => BgMode.PlainWhite };
        TxtPhotoStatus.Text = "Processing photo...";
        PosPanel.IsEnabled = false;
        row.Status = "Processing";
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons(); UpdateProgress();
        try
        {
            var job = await Task.Run(() => _owner.Svc.ProcessPhoto(row.PhotoPath, mode));
            lock (_photoLock)
            {
                row.Cutout?.Dispose(); row.WindowImage?.Dispose();
                row.Cutout = job.Cutout;
                row.AutoTransform = job.AutoTransform;
                row.BgMethod = job.BgMethod;
                row.Warning = job.Warning;
                if (keepNudge) { row.Zoom = kZ; row.OffsetX = kX; row.OffsetY = kY; }
                else { row.Zoom = 1; row.OffsetX = 0; row.OffsetY = 0; }
                if (job.AutoTransform != null)
                {
                    row.AutoScale = job.AutoTransform.Scale;
                    row.AutoOffsetX = job.AutoTransform.OffsetX;
                    row.AutoOffsetY = job.AutoTransform.OffsetY;
                }
                Recompose(row);
            }
            // persist cutout for resume
            if (row.Cutout != null)
            {
                var cp = _owner.Svc.CachePhoto(row.Cutout, $"B{row.RowId}");
                row.CutoutPath = cp;
            }
            var bgNote = job.BgMethod switch
            {
                "skipped-transparent" => "Background already transparent — removal skipped.",
                "skipped-manual" => "Background removal off — photo used as-is.",
                "plain-white" => "Plain-white background removed.",
                "fallback" => "Background removal unavailable — photo used as-is.",
                _ => null
            };
            TxtPhotoStatus.Text = string.Join(" ", new[] { bgNote, job.Warning ?? "Photo ready — adjust and approve." }
                .Where(s => s != null));
            if (ReferenceEquals(row, _current)) { SyncPanelFromRow(); PosPanel.IsEnabled = job.Cutout != null; }
            if (row.Status is "Processing" or "Draft" or "NeedsPhoto" or "Failed") row.Status = "NeedsReview";
            row.Error = "";
            _owner.PersistBatchRow(row);
            _owner.RefreshBatchThumbsPublic();
            SchedulePreview();
            UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons(); UpdateProgress();
        }
        catch (Exception ex)
        {
            row.Status = "Failed"; row.Error = ex.Message;
            TxtPhotoStatus.Text = $"Photo failed: {ex.Message}";
            _owner.PersistBatchRow(row);
            UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons(); UpdateProgress();
        }
    }

    // ---------------- preview ----------------

    private void SchedulePreview()
    {
        _previewDebounce.Stop();
        _previewDebounce.Start();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) { _zoomFactor = Math.Min(4, _zoomFactor * 1.25); ApplyCardSize(); }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) { _zoomFactor = Math.Max(0.25, _zoomFactor / 1.25); ApplyCardSize(); }
    private void ZoomFit_Click(object sender, RoutedEventArgs e) { _zoomFactor = 1.0; ApplyCardSize(); }

    private void ApplyCardSize()
    {
        if (_lastCardW <= 0 || _lastCardH <= 0) return;
        var availW = Math.Max(80, PreviewScroll.ViewportWidth - 32);
        var availH = Math.Max(80, PreviewScroll.ViewportHeight - 32);
        var fit = Math.Min(availW / _lastCardW, availH / _lastCardH);
        fit = Math.Min(fit, 1.5);   // never upscale a card render beyond 1.5x
        var s = fit * _zoomFactor;
        ImgPreview.Width = _lastCardW * s;
        ImgPreview.Height = _lastCardH * s;
    }

    private async Task UpdatePreviewAsync()
    {
        var row = _current;
        if (_closed || row == null) { ImgPreview.Source = null; TxtPreviewHint.Visibility = Visibility.Visible; return; }
        var f = (row.Name, row.Blood, row.Position, row.Uid, row.Contract, row.PrintDate);
        if (f.Name.Length < 2 || f.Uid.Length < 3)
        {
            ImgPreview.Source = null;
            _lastCardW = _lastCardH = 0;
            TxtPreviewHint.Visibility = Visibility.Visible;
            UpdatePrintEdgesVisibility();
            return;
        }
        var req = ++_previewRequest;
        byte[]? pixels = null; int pw = 0, ph = 0;
        try
        {
            (pixels, pw, ph) = await Task.Run(() =>
            {
                // Clone under the lock: the UI thread may dispose
                // row.WindowImage in Recompose while we render — a shared
                // reference here is a native SkiaSharp use-after-free.
                SKBitmap? win;
                lock (_photoLock) { win = row.WindowImage?.Copy(); }
                using (win)
                {
                    using var card = CardService.RenderCard(f.Name, f.Blood, f.Position,
                        f.Uid, f.Contract, f.PrintDate, win);
                    return (card.GetPixelSpan().ToArray(), card.Width, card.Height);
                }
            });
        }
        catch (Exception ex)
        {
            if (req == _previewRequest) TxtStatus.Text = $"Preview error: {ex.Message}";
            return;
        }
        if (req != _previewRequest || pixels == null) return;
        ImgPreview.Source = ToWriteableBitmap(pixels, pw, ph);
        _lastCardW = pw; _lastCardH = ph;
        ApplyCardSize();
        TxtPreviewHint.Visibility = Visibility.Collapsed;
        UpdatePrintEdgesVisibility();
    }

    private void UpdatePrintEdgesVisibility()
    {
        RctPrintEdges.Visibility = ChkPrintEdges.IsChecked == true && ImgPreview.Source != null
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PrintEdges_Changed(object sender, RoutedEventArgs e) => UpdatePrintEdgesVisibility();

    private static WriteableBitmap ToWriteableBitmap(byte[] bgra, int w, int h)
    {
        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, w, h), bgra, w * 4, 0);
        wb.Freeze();
        return wb;
    }

    // ---------------- tabs ----------------

    private void TabDetails_Click(object sender, RoutedEventArgs e) => SetTab(details: true);
    private void TabHistory_Click(object sender, RoutedEventArgs e) => SetTab(details: false);

    private void SetTab(bool details)
    {
        PnlDetails.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        PnlHistory.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
        BtnTabDetails.BorderBrush = details ? (Brush)FindResource("PrimaryBrush") : Brushes.Transparent;
        BtnTabDetails.Foreground = details ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("MutedBrush");
        BtnTabHistory.BorderBrush = !details ? (Brush)FindResource("PrimaryBrush") : Brushes.Transparent;
        BtnTabHistory.Foreground = !details ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("MutedBrush");
        if (!details) UpdateHistory();
    }

    private void UpdateHistory()
    {
        if (PnlHistory.Visibility != Visibility.Visible || _current == null) return;
        try
        {
            var uid = Core.Uid.Normalize(_current.Uid);
            var emp = uid == null ? null : _owner.Svc.Store.FindEmployeeByUid(uid);
            if (emp == null) { TxtHistory.Text = "No previous issues for this ID."; return; }
            var issues = _owner.Svc.Store.IssuesForEmployee(emp.Id)
                .OrderByDescending(i => i.IssuedAt).ToList();
            if (issues.Count == 0) { TxtHistory.Text = "No previous issues for this ID."; return; }
            TxtHistory.Text = string.Join("\n\n", issues.Select(i =>
                $"Version {i.Version} — issued {i.IssuedAt.ToLocalTime():dd/MM/yyyy HH:mm} — valid until {i.ValidUntil:dd/MM/yyyy}"));
        }
        catch (Exception ex) { TxtHistory.Text = $"Could not load history: {ex.Message}"; }
    }

    // ---------------- row actions ----------------

    /// <summary>Shared pre-issue checks for one row. Returns an error message or null.</summary>
    private string? ValidateRowForIssue(BatchRow row)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _rows)
            if (!ReferenceEquals(r, row) && Core.Uid.Normalize(r.Uid) is { } nu) seen.Add(nu);
        var err = BatchValidator.Validate(
            new BatchRowData(row.Uid, row.Name, row.Blood, row.Position, row.Contract,
                row.PrintDateText, row.PhotoPath),
            seen,
            // Re-issue and Replace-on-issue rows target an existing employee on
            // purpose — the uidExists guard only applies to new cards.
            row.CardType is "Re-issue" or "Replace on issue"
                ? _ => false
                : uid => _owner.Svc.Store.FindEmployeeByUid(uid) != null);
        if (err != null) return $"Cannot issue: {err}.";
        if (row.Cutout == null)
            return "Photo not processed yet — wait for processing or use Replace.";
        return null;
    }

    /// <summary>
    /// Issues one row through the owner's single issue path. confirm=false skips
    /// the per-row dialog (batch issue confirms once up front); quiet=true
    /// suppresses per-row result dialogs (batch shows a summary instead).
    /// </summary>
    internal async Task<IDForge.Core.Issuing.IssueOutcome?> IssueRowAsync(BatchRow row, bool confirm, bool quiet)
    {
        if (row.Status == "Issued") return null;   // single-issue rule
        var problem = ValidateRowForIssue(row);
        if (problem != null) { TxtStatus.Text = problem; return null; }

        var validUntil = Validity.CalculateValidUntil(row.PrintDate, row.Contract);
        var uidNorm = Core.Uid.Normalize(row.Uid);
        var isReissue = uidNorm != null && _owner.Svc.Store.FindEmployeeByUid(uidNorm) != null;
        if (!_owner.EnsureIssueOutputFolder(this)) return null;
        if (confirm && !IssueDialogs.ConfirmIssue(this, row.Name, row.Uid, validUntil, isReissue))
            return null;

        // Approved is transient: set it only once the issue is really going ahead.
        row.Approved = true;
        row.Status = "Approved";
        _owner.PersistBatchRow(row);
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons(); UpdateProgress(); UpdateIssueBatchButton();

        // "Replace on issue" rows confirm the record replacement before issuing.
        if (row.CardType == "Replace on issue")
        {
            var choice = await _owner.ConfirmReplaceOnIssueAsync(row, this);
            if (choice == MainWindow.ReplaceChoice.UseSaved)
            {
                var savedEmp = row.UidConflictEmployee;
                if (savedEmp != null) _owner.ApplySavedEmployeeToRow(row, savedEmp);
                TxtStatus.Text = "Filled from the saved record — it is now a Re-issue.";
                UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
                UpdateProgress(); UpdateIssueBatchButton(); _view.Refresh();
                return null;
            }
            if (choice == MainWindow.ReplaceChoice.Cancel)
            {
                TxtStatus.Text = "Issue cancelled — the row stays Replace on issue.";
                return null;
            }
            _owner.SnapshotEmployeeBeforeReplace(row);
        }

        row.AttemptCount++;
        _owner.PersistBatchRow(row);           // persist attempt so RowId/key are stable
        var key = $"batchrow:{row.RowId}:attempt:{row.AttemptCount}";
        var outcome = await _owner.IssueBatchRowAsync(row, key);
        if (outcome.Success)
        {
            row.Status = "Issued";
            row.Error = "";
            row.CardIssueId = outcome.Issue?.Id;
            _owner.PersistBatchRow(row);
            if (!quiet)
            {
                ShowIssueSuccess(row, outcome, outcome.Issue?.ValidUntil ?? validUntil);
                TxtStatus.Text = $"Issued {rowLabel(row)}.";
                // R5: the selection stays on the same card after a single issue.
            }
            _owner.RefreshRecordsPublic();
        }
        else
        {
            row.Status = "Failed";
            row.Error = outcome.Error ?? "unknown";
            _owner.PersistBatchRow(row);
            if (!quiet)
                IssueDialogs.ShowIssueFailed(this, outcome.Step ?? "issue", outcome.Error ?? "unknown");
        }
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
        UpdateProgress(); UpdateIssueBatchButton();
        _view.Refresh();
        _owner.UpdateBatchSummary();
        return outcome;
    }

    /// <summary>"Saved to Records…" dialog with Open folder / Next card buttons
    /// (shared AppDialog template, Phase 7).</summary>
    private bool ShowIssueSuccess(BatchRow row, IDForge.Core.Issuing.IssueOutcome outcome, DateOnly validUntil)
        => IssueDialogs.ShowIssueResult(this, row.Uid, validUntil, outcome.PngPath, outcome.PdfPath);

    /// <summary>"Approve &amp; next" (R2/R3, Ctrl+Enter): approves the whole card
    /// (details + photo + background) and moves to the next card that is not yet
    /// approved. Stays put when none exists.</summary>
    private void ApproveNext_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        SyncFormToRow();
        var row = _current;
        if (row.Status == "Issued") { TxtStatus.Text = $"{rowLabel(row)} already issued."; return; }
        if (row.Status == "Skipped") { row.Status = "NeedsReview"; }  // include again, then approve
        row.Approved = true;
        _owner.PersistBatchRow(row);
        _owner.UpdateBatchSummary();
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
        UpdateProgress(); UpdateIssueBatchButton(); _view.Refresh();
        TxtStatus.Text = $"Approved {rowLabel(row)} — issue later with Issue batch.";
        MoveToNextActionable();
    }

    /// <summary>"Skip for now" / "Include again" (R14): toggles the skipped
    /// state, then moves to the next card that is not yet approved.</summary>
    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        SyncFormToRow();
        var row = _current;
        if (row.Status == "Skipped")
        {
            row.Status = "NeedsReview";
            row.Approved = false;
            _owner.PersistBatchRow(row);
            TxtStatus.Text = $"Included {rowLabel(row)} again.";
        }
        else
        {
            row.Status = "Skipped";
            row.Approved = false;
            _owner.PersistBatchRow(row);
            TxtStatus.Text = $"Skipped {rowLabel(row)}.";
        }
        _owner.UpdateBatchSummary();
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
        UpdateProgress(); UpdateIssueBatchButton(); _view.Refresh();
        MoveToNextActionable();
    }

    /// <summary>"Unapprove" link (R13): returns an approved card to Ready to
    /// review. Hidden for issued cards — those can only be re-issued.</summary>
    private void Unapprove_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var row = _current;
        if (row.Status == "Issued" || !row.Approved) return;
        row.Approved = false;
        if (row.Status == "Approved") row.Status = "NeedsReview";
        _owner.PersistBatchRow(row);
        _owner.UpdateBatchSummary();
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
        UpdateProgress(); UpdateIssueBatchButton(); _view.Refresh();
        TxtStatus.Text = $"Unapproved {rowLabel(row)}.";
    }

    /// <summary>"Issue this card only" (R4, Ctrl+I): issues the current row with
    /// confirmation. The selection stays on the same card (R5).</summary>
    private async void IssueThis_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        SyncFormToRow();
        ValidateRowInline();
        var row = _current;
        if (row.Status == "Issued") { TxtStatus.Text = $"{rowLabel(row)} already issued."; return; }
        if (TryResolveConflictByReissue(row)) { UpdateActionButtons(); return; }

        BtnIssueThis.IsEnabled = false;
        TxtStatus.Text = "Issuing...";
        try { await IssueRowAsync(row, confirm: true, quiet: false); }
        finally { UpdateActionButtons(); }
    }

    /// <summary>"Re-issue card" on an unresolved UID conflict: opens the Re-issue
    /// dialog; confirming marks the row Re-issue and approved.</summary>
    private bool TryResolveConflictByReissue(BatchRow row)
    {
        if (row.UidConflict != "existing" || row.CardType is "Re-issue" or "Replace on issue")
            return false;
        var emp = row.UidConflictEmployee;
        var lastIssue = emp != null ? _owner.Svc.Store.LatestIssue(emp.Id) : null;
        var today = Validity.TodayInDhaka();
        var issuedOn = lastIssue?.IssuedAt.LocalDateTime ?? today.ToDateTime(TimeOnly.MinValue);
        var dlg = new IDForge.Dialogs.ReissueDialog(
            Messages.ReissueHeading(string.IsNullOrWhiteSpace(row.Name) ? row.Uid : row.Name),
            Messages.ReissueBody(issuedOn), today,
            d => Core.DateInput.ValidateReissue(d, lastIssue?.PrintDate))
        { Owner = this };
        if (dlg.ShowDialog() != true)
        {
            TxtStatus.Text = "Re-issue cancelled.";
            return true;   // handled — do not issue
        }
        if (dlg.PrintDate is { } pd) row.PrintDateText = pd.ToString("yyyy-MM-dd");
        row.CardType = "Re-issue";
        row.UidConflictEmployee = null;
        row.UidConflictIssuedOn = "";
        row.UidConflict = "";
        row.UidConflictChoice = "saved";
        row.UidConflictChoiceForUid = Core.Uid.Normalize(row.Uid) ?? row.Uid;
        row.Approved = true;
        row.Error = "";
        _owner.PersistBatchRow(row);
        _owner.UpdateBatchSummary();
        UpdateBanner(row); UpdateStatusBlock(row); UpdateActionButtons();
        UpdateProgress(); UpdateIssueBatchButton(); _view.Refresh();
        TxtStatus.Text = $"Marked {rowLabel(row)} as Re-issue.";
        return true;
    }

    private static string rowLabel(BatchRow r) => string.IsNullOrWhiteSpace(r.Name) ? r.Uid : $"{r.Name} ({r.Uid})";
}

/// <summary>Inverts a bool for Visibility bindings (plan row template).</summary>
public sealed class InvertBoolToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Shared issue confirmations + result dialogs — all rendered through
/// the AppDialog template with catalogue wording (Phase 7).</summary>
public static class IssueDialogs
{
    /// <summary>Pre-issue confirm. Honors the 'confirm before issue' setting;
    /// always shows for re-issue / UID change.</summary>
    /// <summary>Test hook: replaces the modal confirm. Args: owner,name,uid,validUntil,isReissue.</summary>
    internal static Func<Window, string, string, DateOnly, bool, bool>? ConfirmOverride;

    public static bool ConfirmIssue(Window owner, string name, string uid, DateOnly validUntil, bool isReissue)
    {
        if (!isReissue && !AppSettings.ConfirmBeforeIssue) return true;
        if (ConfirmOverride != null) return ConfirmOverride(owner, name, uid, validUntil, isReissue);
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = owner, Title = "Issue card",
            Heading = Messages.ConfirmIssueHeading(name),
            Sentence = isReissue
                ? "This replaces the existing card."
                : "Check the details, then issue."
        };
        // §9.2 summary: Employee ID / validity / files / save folder.
        var summary = new StackPanel();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = new (string Label, string Value)[]
        {
            ("Employee ID", uid),
            ("Valid", $"until {validUntil:dd/MM/yyyy}"),
            ("Files", "Image (PNG)" + (AppSettings.IncludePdf ? " + PDF" : "")),
            ("Saved to", AppSettings.SaveFolder),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            var lb = new TextBlock { Text = rows[i].Label, FontSize = 12,
                Foreground = (Brush)dlg.FindResource("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Top };
            Grid.SetRow(lb, i);
            var vl = new TextBlock { Text = rows[i].Value, FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = rows[i].Value };
            Grid.SetRow(vl, i); Grid.SetColumn(vl, 1);
            if (i > 0) { lb.Margin = new Thickness(0, 6, 0, 0); vl.Margin = new Thickness(0, 6, 0, 0); }
            grid.Children.Add(lb); grid.Children.Add(vl);
        }
        var box = new Border
        {
            Background = (Brush)dlg.FindResource("PanelLightBrush"),
            BorderBrush = (Brush)dlg.FindResource("BorderBrush"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12), Child = grid
        };
        summary.Children.Add(box);
        dlg.SetBody(summary);
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        dlg.AddButton("Issue card", () => dlg.CloseWith(true), isDefault: true);
        dlg.ShowDialog();
        return dlg.Result is true;
    }

    /// <summary>Issue result — spec "Success issued" is a banner on the main
    /// window; in Review the operator needs Open folder / Next card, so the
    /// result stays a dialog using the shared template.</summary>
    public static void ShowIssued(Window owner, string uid, DateOnly validUntil, string? png, string? pdf)
    {
        var name = uid;
        IDForge.Dialogs.AppDialog.Info(owner, "Card issued",
            Messages.IssueResultHeading(name),
            Messages.IssueResultBody(uid, validUntil, png, pdf));
    }

    public static void ShowIssueFailed(Window owner, string step, string reason)
    {
        IDForge.Dialogs.AppDialog.Error(owner, "Card not issued",
            Messages.IssueFailedHeading,
            Messages.IssueFailedBody(step, reason));
    }

    /// <summary>Per-row issue result inside Review ("Saved to Records…" with
    /// Open folder / Next card). Returns true when the operator chose Next.</summary>
    public static bool ShowIssueResult(Window owner, string uid, DateOnly validUntil,
        string? png, string? pdf)
    {
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = owner, Title = "Card issued",
            Heading = Messages.IssueResultHeading(uid)
        };
        dlg.SetBodyText(Messages.IssueResultBody(uid, validUntil, png, pdf));
        var next = false;
        var bOpen = dlg.AddButton("Open folder", onClick: () =>
        {
            try
            {
                if (png != null)
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{png}\"");
            }
            catch { /* best effort */ }
            dlg.CloseWith();
        });
        dlg.AddButton("Next card", isDefault: true, onClick: () => { next = true; dlg.CloseWith(true); });
        dlg.ShowDialog();
        return next;
    }
}

// AppSettings moved to src/IDForge/AppSettings.cs (extended for Phase 2).
