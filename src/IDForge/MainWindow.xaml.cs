using System.Collections.Concurrent;
using System.IO;
using System.Text;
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

public partial class MainWindow : Window
{
    private readonly CardService _svc;

    // New-card state
    internal SKBitmap? _cutout;      // internal for tests
    internal SKBitmap? _windowImage; // internal for tests
    private WindowTransform _autoTransform = WindowTransform.Identity;
    private string? _photoPath;
    private DateTime? _photoAddedAt;
    private float _nudgeZoom = 1f, _nudgeX, _nudgeY;
    
    private Employee? _editingEmployee;
    private bool _restoringDraft;
    private bool _previewZoomFit = true;   // Fit resets; −/+ step a factor on top of fit
    private double _previewZoom = 1.0;
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    // Records state
    private Employee? _selectedEmployee;
    private CardIssue? _selectedIssue;

    // New card popup (records parity §5.3, D9/D13): PageNewCard is reparented
    // into this window so the popup is literally the same layout.
    private NewCardPopupWindow? _popupWindow;
    private string? _popupIssuedUid;
    private Employee? _popupEmployee;
    private string? _popupMode;          // null = inline new card; "edit" / "reissue" in popup
    private bool _popupDirty;
    private string _areaBeforePopup = "records";
    /// <summary>Test seam: when set and returns true, the popup is shown by the
    /// override (e.g. modeless) and ShowDialog is skipped.</summary>
    internal static Func<NewCardPopupWindow, bool>? PopupShowOverride;
    /// <summary>Dialogs opened from the New card form must be owned by the
    /// popup while it is up, or they can surface behind it.</summary>
    private Window DialogOwner => (Window?)_popupWindow ?? this;

    // Batch state — rows are persisted to BatchSessions/BatchRows (plan §7).
    private readonly System.Collections.ObjectModel.ObservableCollection<BatchRow> _batchRows = new();
    private string _batchFilter = "all";
    private string _batchSessionName = "";
    private long _batchSessionId;
    private CancellationTokenSource? _batchCts;
    private readonly List<string> _batchLog = new();
    private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0xA1, 0x2A, 0x26));

    // Preview debounce + stale-render guard
    private readonly DispatcherTimer _previewDebounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _previewRequest;

    // Guards _cutout/_windowImage/_autoTransform: the preview renders them on a
    // background thread while the UI thread disposes/replaces them on slider
    // ticks — an unguarded dispose mid-render is a native crash (no managed
    // exception, process just exits).
    private readonly object _photoLock = new();

    public MainWindow()
    {
        InitializeComponent();
        FitWindowToWorkArea();
        Closed += (_, _) => AppSettings.WindowBounds = (Left, Top, Width, Height);
        Title = $"IDForge v{AppInfo.Version}";
        _svc = new CardService();
        _previewDebounce.Tick += (_, _) => { _previewDebounce.Stop(); _ = UpdatePreviewAsync(); };
        _bannerTimer.Tick += BannerTimer_Tick;

        CmbBlood.ItemsSource = Config.BloodGroups;
        CmbBlood.SelectedItem = "N/A";
        CardOptions.Changed += OnCardOptionsChanged;
        Closed += (_, _) => CardOptions.Changed -= OnCardOptionsChanged;
        DpPrintDate.SelectedDate = DefaultPrintDateValue();
        _draftTimer.Tick += (_, _) => { _draftTimer.Stop(); SaveDraftNow(); };
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            _undoEmployeeId = 0;
            PnlUndo.Visibility = Visibility.Collapsed;
        };

        // Batch grid combo columns are DataGridTemplateColumns now (ItemsSource
        // bound in XAML); nothing to wire here.
        DgBatch.ItemsSource = _batchRows;
        CollectionViewSource.GetDefaultView(_batchRows).Filter = BatchRowFilter;
        // Fix L: one recount path — every collection change (add, delete,
        // duplicate, paste, import, clear) refreshes counts, badge, header,
        // and review gating. Handlers must not call UpdateBatchSummary for
        // collection mutations; in-place edits still go through
        // PersistBatchRow, which calls it for non-collection changes.
        _batchRows.CollectionChanged += (_, _) => UpdateBatchSummary();
        // §2.7: status-pill spinners rotate via a render timer (a Storyboard
        // inside the virtualized cell template caused a layout loop).
        _spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _spinnerTimer.Tick += (_, _) => SpinBatchIcons();
        DgBatch.SelectionChanged += (_, _) =>
        {
            // Multi-select is checkbox-driven (BatchRow.IsSelected); grid
            // selection only moves the "current" row and must not clear checks.
            UpdateBatchFooter();
        };
        PnlBatchToolbar.SizeChanged += (_, _) => UpdateBatchToolbarLayout();
        TxtName.TextChanged += (_, _) => UpdateNameHint();
        WireDataToolsPopup();
        InitShell();

        // J-E: auto-purge deleted records once at startup; the count is
        // reported in the status bar. Refreshes never purge.
        var purged = PurgeDeletedRecordsAtStartup();
        if (purged > 0)
            SetStatus($"Purged {purged} deleted record{(purged == 1 ? "" : "s")} older than 30 days.");
        RefreshRecords();
        // The resume prompt is a modal dialog — it must wait until the window
        // is shown, or AppDialog's Owner assignment throws ("Window that has
        // not been shown previously") and the app fails to start.
        Loaded += (_, _) =>
        {
            App.MaybeShowCrashReport(this);
            MaybeOfferResume();
        };
        SchedulePreview();
    }

    private bool _startupPurgeDone;

    /// <summary>Purge deleted records older than 30 days — startup only (J-E).</summary>
    internal int PurgeDeletedRecordsAtStartup()
    {
        if (_startupPurgeDone) return 0;
        _startupPurgeDone = true;
        try { return _svc.Store.PurgeDeletedOlderThan(30); }
        catch { return 0; }
    }

    // ---------------- batch session persistence (plan §7) ----------------

    internal CardService Svc => _svc;
    internal string OutputDir => AppPaths.OutputDir;
    internal System.Collections.ObjectModel.ObservableCollection<BatchRow> BatchRows => _batchRows;
    private void EnsureBatchSession(string? name = null)
    {
        if (_batchSessionId == 0)
        {
            _batchSessionName = name ?? _svc.Store.NextDefaultBatchSessionName();
            _batchSessionId = _svc.Store.CreateBatchSession(_batchSessionName);
        }
    }

    /// <summary>Display name for the batch header/title (stored names are "Batch yyyy-MM-dd HH:mm").</summary>
    private string BatchDisplayName =>
        string.IsNullOrWhiteSpace(_batchSessionName) ? "Batch" : FormatBatchName(_batchSessionName);

    /// <summary>Batch name shown in the Review window header.</summary>
    internal string BatchDisplayNameForReview => BatchDisplayName;

    /// <summary>Refreshes row thumbnails/previews — callable from ReviewWindow.</summary>
    internal void RefreshBatchThumbsPublic() => RefreshBatchThumbs();
    internal void RefreshBatchDerivedForTest() => RefreshBatchDerived();

    /// <summary>Test seam: attaches the same per-row change hooks the add paths use.</summary>
    internal void WatchBatchRow(BatchRow row) => HookRow(row);

    /// <summary>Persists a row's current state to BatchRows (called on every change).</summary>
    internal void PersistBatchRow(BatchRow row)
    {
        if (_closed) return;   // window closing — store may already be disposed
        try
        {
            EnsureBatchSession();
            row.SessionId = _batchSessionId;
            row.RowId = _svc.Store.SaveBatchRow(row.ToEntry());
            MarkBatchSaved();
        }
        catch (Exception ex)
        {
            TxtBatchStatus.Text = $"Save failed: {ex.Message}";
        }
        finally
        {
            // Recount on every persist attempt — a failed save must not leave
            // the progress card showing stale counts.
            UpdateBatchSummary();
        }
    }

    /// <summary>Test hook: replace the modal "resume batch?" prompt (headless tests).</summary>
    public static bool SkipResumePrompt;

    /// <summary>Test hook: replace the resume prompt's confirm dialog. Arg = open row count.</summary>
    internal static Func<int, bool>? ConfirmResumeBatch;

    /// <summary>Test hook: skip re-processing the draft's photo (native pipeline, headless tests).</summary>
    public static bool SkipDraftPhotoRestore;

    internal void MaybeOfferResume()
    {
        if (SkipResumePrompt) return;
        var sess = _svc.Store.LatestOpenSession();
        if (sess == null) return;
        var entries = _svc.Store.BatchRows(sess.Id);
        if (entries.Count == 0) { _svc.Store.CompleteBatchSession(sess.Id); return; }
        var ok = ConfirmResumeBatch?.Invoke(entries.Count)
            ?? IDForge.Dialogs.AppDialog.Confirm(this, "Unfinished batch",
                Messages.ResumeBatchHeading, Messages.ResumeBatchBody(entries.Count),
                "Resume");
        if (!ok)
        {
            // Cancel = dismiss: don't offer again at startup. Complete ALL open
            // sessions, not just the newest — otherwise the next launch offers the
            // next-older one. Sessions stay listed under Manage batches.
            _svc.Store.CompleteAllOpenBatchSessions();
            return;
        }
        _batchSessionId = sess.Id;
        _batchSessionName = sess.Name;
        foreach (var e in entries)
        {
            var row = BatchRow.FromEntry(e);
            HookRow(row);
            _batchRows.Add(row);
        }
        TxtBatchStatus.Text = $"Resumed batch: {_batchRows.Count} rows.";
        UpdateBatchSummary();
    }

    internal void RefreshRecordsPublic() => RefreshRecords();

    /// <summary>
    /// The single issue call used by batch review (plan §5). Returns the outcome;
    /// the caller updates row state. RequireNewUid blocks UIDs already in Records.
    /// </summary>
    internal async Task<IDForge.Core.Issuing.IssueOutcome> IssueBatchRowAsync(BatchRow row, string issueKey)
    {
        var auto = row.AutoTransform;
        WindowTransform? t = null;
        if (auto != null)
            t = new WindowTransform(
                auto.Scale * (float)row.Zoom,
                auto.OffsetX + (float)row.OffsetX,
                auto.OffsetY + (float)row.OffsetY);
        var photoInfo = row.Cutout != null
            ? new IDForge.Core.Issuing.IssuePhotoInfo(
                row.PhotoPath, row.BgMode, row.Zoom, row.OffsetX, row.OffsetY,
                row.AutoScale, row.AutoOffsetX, row.AutoOffsetY)
            : null;
        // Re-issue rows target an existing employee on purpose; RequireNewUid
        // only guards rows that are meant to be new cards.
        var isReissue = row.Uid != null
            && _svc.Store.FindEmployeeByUid(Core.Uid.Normalize(row.Uid) ?? row.Uid) != null;
        var req = new IDForge.Core.Issuing.IssueRequest(
            row.Uid, row.Name, row.Blood, row.Position, row.Contract,
            row.PrintDate, row.Cutout, t, issueKey,
            Detail: $"Batch row {row.RowId}", RequireNewUid: !isReissue,
            IncludePdf: AppSettings.IncludePdf, PhotoInfo: photoInfo);
        return await Task.Run(() =>
        {
            // Dedicated store — SqliteConnection is not thread-safe and must
            // never be shared between the UI thread and issue workers.
            using var store = new CardStore(_svc.DbPath);
            return new IDForge.Core.Issuing.CardIssuer(store, AppSettings.SaveFolder).Issue(req);
        });
    }

    // ---------------- helpers ----------------

    private static WriteableBitmap ToWriteableBitmap(byte[] bgra, int w, int h)
    {
        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, w, h), bgra, w * 4, 0);
        wb.Freeze();
        return wb;
    }

    private void SetStatus(string msg) => TxtStatus.Text = msg;

    // ---- Phase 7: success banner ("Card issued for {Name}." 6 s, hover-persistent)
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool _bannerHovered;

    internal void ShowSuccessBanner(string text)
    {
        TxtSuccessBanner.Text = text;
        PnlSuccessBanner.Visibility = Visibility.Visible;
        _bannerTimer.Stop();
        if (!_bannerHovered) _bannerTimer.Start();
    }

    private void SuccessBanner_MouseEnter(object sender, MouseEventArgs e)
    {
        _bannerHovered = true;
        _bannerTimer.Stop();   // stays while hovered
    }

    private void SuccessBanner_MouseLeave(object sender, MouseEventArgs e)
    {
        _bannerHovered = false;
        _bannerTimer.Stop();
        _bannerTimer.Start();
    }

    internal void BannerTimer_Tick(object? sender, EventArgs e)
    {
        _bannerTimer.Stop();
        _bannerHovered = false;
        PnlSuccessBanner.Visibility = Visibility.Collapsed;
    }

    /// <summary>Photo status line: info messages are neutral with an icon; red is for errors only.</summary>
    internal void SetPhotoStatus(string msg, bool isError = false)
    {
        TxtPhotoStatus.Text = !isError && msg.Length > 0 ? "ℹ " + msg : msg;
        TxtPhotoStatus.Foreground = isError
            ? (Brush)FindResource("ErrorBrush") : (Brush)FindResource("MutedBrush");
    }

    /// <summary>True when a word has an uppercase letter right after a lowercase one ("mEHDI").</summary>
    internal static bool HasMixedCapitals(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        foreach (var word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            for (var i = 1; i < word.Length; i++)
                if (char.IsUpper(word[i]) && char.IsLower(word[i - 1])) return true;
        return false;
    }

    private void UpdateNameHint()
    {
        if (TxtNameHint == null) return;
        TxtNameHint.Visibility = HasMixedCapitals(TxtName?.Text)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SchedulePreview()
    {
        _previewDebounce.Stop();
        _previewDebounce.Start();
    }

    private void Field_Changed(object sender, SelectionChangedEventArgs e) => NewCardUiChanged();
    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (sender == TxtUid) Uid_TextChanged(sender, e);
        else NewCardUiChanged();
    }
    private void Field_Changed(object sender, RoutedEventArgs e) => NewCardUiChanged();

    /// <summary>Side-effects of any New Card field change: preview, validity, chips, autosave.</summary>
    private void NewCardUiChanged()
    {
        if (!_shellReady) return;   // Checked/SelectionChanged fire during InitializeComponent
        if (_popupWindow != null) _popupDirty = true;   // §2.3 unsaved-changes tracking
        SchedulePreview();
        UpdateValidityLine();
        UpdateFooterChips();
        UpdateApproveButton();
        ScheduleDraftSave();
    }

    private (string name, string blood, string position, string uid, string contract, DateOnly printDate) GetForm()
    {
        var name = TxtName.Text.Trim();
        var blood = CmbBlood.SelectedItem as string ?? "N/A";
        var position = CmbPosition.SelectedItem as string ?? "";
        var uid = Core.Uid.Normalize(TxtUid.Text) ?? "";
        var contract = SelectedContractLabel();
        var printDate = DpPrintDate.SelectedDate is DateTime dt
            ? DateOnly.FromDateTime(dt) : Validity.TodayInDhaka();
        return (name, blood, position, uid, contract, printDate);
    }

    /// <summary>Letters and digits only — symbols never reach the field.</summary>
    private void Uid_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = e.Text.Any(c => !char.IsLetterOrDigit(c));

    /// <summary>
    /// Keeps the field to letters and digits (covers paste, which bypasses
    /// PreviewTextInput) and strips a pasted "UID" prefix — the prefix is
    /// added to the card for the operator.
    /// </summary>
    private void Uid_TextChanged(object sender, TextChangedEventArgs e)
    {
        var uid = Core.Uid.Normalize(new string(TxtUid.Text.Where(char.IsLetterOrDigit).ToArray())) ?? "";
        if (uid.Length > Core.Uid.MaxLength) uid = uid[..Core.Uid.MaxLength];
        if (uid != TxtUid.Text)
        {
            var caret = TxtUid.CaretIndex;
            TxtUid.Text = uid;
            TxtUid.CaretIndex = Math.Min(caret, uid.Length);
        }
        TxtUidCount.Text = $"{uid.Length} / {Core.Uid.MaxLength}";
        UpdateUidStatus();
        NewCardUiChanged();
    }

    /// <summary>Rewrites the UID field to its normalized digit form on focus loss.</summary>
    private void Uid_LostFocus(object sender, RoutedEventArgs e)
    {
        var n = Core.Uid.Normalize(TxtUid.Text);
        if (n != null && n != TxtUid.Text.Trim()) TxtUid.Text = n;
        UpdateUidStatus();
    }

    /// <summary>Catalogue wording: length error, existing-card error, or "new employee".</summary>
    private void UpdateUidStatus()
    {
        var digits = new string(TxtUid.Text.Where(char.IsLetterOrDigit).ToArray());
        string msg = "";
        Brush? color = null;
        Employee? dup = null;
        if (digits.Length > 0)
        {
            if (!Core.Uid.IsValid(digits))
            {
                msg = $"Employee ID must be {Core.Uid.MinLength} to {Core.Uid.MaxLength} letters or digits. " +
                      $"You've entered {digits.Length}.";
                color = FindResource("ErrorBrush") as Brush ?? Brushes.Red;
            }
            else
            {
                var existing = _svc?.Store.FindEmployeeByUid(digits);
                if (existing != null && existing.Id == _editingEmployee?.Id)
                {
                    msg = "Existing record — issuing saves a new card version";
                    color = FindResource("MutedBrush") as Brush;
                }
                else if (existing != null)
                {
                    dup = existing;
                    var issue = _svc.Store.LatestIssue(existing.Id);
                    var when = issue?.IssuedAt.LocalDateTime.ToString("dd/MM/yyyy")
                               ?? existing.CreatedAt.LocalDateTime.ToString("dd/MM/yyyy");
                    msg = $"UID already exists — issued to {existing.Name} on {when}.";
                    color = FindResource("ErrorBrush") as Brush ?? Brushes.Red;
                }
                else
                {
                    msg = "New employee — no existing card with this ID";
                    color = FindResource("SuccessBrush") as Brush ?? Brushes.Green;
                }
            }
        }
        _uidDuplicate = dup;
        ErrUid.Text = msg;
        ErrUid.Foreground = color ?? Brushes.Gray;
        IcoUidOk.Visibility = dup == null && Core.Uid.IsValid(digits)
            && _svc?.Store.FindEmployeeByUid(digits) == null
                ? Visibility.Visible : Visibility.Collapsed;
        if (LnkOpenRecord != null)
            LnkOpenRecord.Visibility = dup != null ? Visibility.Visible : Visibility.Collapsed;
        if (_shellReady) UpdateApproveButton();   // refresh Issue enabled + blocked note
    }

    /// <summary>Opens Records with the duplicate employee's row selected.</summary>
    internal void OpenRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_uidDuplicate == null) return;
        ShowArea("records");
        RefreshRecords();
        var row = LstRecords.Items.OfType<RecordRow>()
            .FirstOrDefault(r => r.Emp.Id == _uidDuplicate.Id);
        if (row != null)
        {
            LstRecords.SelectedItem = row;
            LstRecords.ScrollIntoView(row);
        }
    }

    private bool FormValid(out string error)
    {
        var f = GetForm();
        error = "";
        if (f.name.Length < 2) { error = "Name is required (min 2 characters)."; return false; }
        if (!Core.Uid.IsValid(f.uid)) { error = $"UID must be {Core.Uid.MinLength}-{Core.Uid.MaxLength} letters or digits."; return false; }
        if (!CardOptions.IsKnownPosition(f.position)) { error = "Select a position."; return false; }
        if (!Config.BloodGroups.Contains(f.blood)) { error = "Select a blood group."; return false; }
        // name fit check happens in render (throws)
        return true;
    }

    private bool _closed;

    private async Task UpdatePreviewAsync()
    {
        if (_closed) return;   // shared test dispatcher keeps timers alive after Close
        var f = GetForm();
        if (f.name.Length < 2 || !Core.Uid.IsValid(f.uid))
        {
            ImgPreview.Source = null;
            TxtPreviewHint.Visibility = Visibility.Visible;
            UpdateCardChrome();
            return;
        }

        var req = ++_previewRequest;
        byte[]? pixels = null;
        int pw = 0, ph = 0;
        try
        {
            // Render + pixel copy off the UI thread; no PNG round-trip.
            // The lock keeps _windowImage alive for the whole render — the UI
            // thread blocks briefly in ComposeWindow/Dispose instead.
            (pixels, pw, ph) = await Task.Run(() =>
            {
                lock (_photoLock)
                {
                    using var card = CardService.RenderCard(f.name, f.blood, f.position,
                        f.uid, f.contract, f.printDate, _windowImage);
                    return (card.GetPixelSpan().ToArray(), card.Width, card.Height);
                }
            });
        }
        catch (ArgumentException ex)
        {
            if (req == _previewRequest) SetStatus(ex.Message);
            return;
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(AppPaths.CrashLogPath, $"{DateTime.Now:O} preview: {ex}\n\n"); } catch { }
            if (req == _previewRequest) SetStatus($"Preview error: {ex.Message}");
            return;
        }

        if (req != _previewRequest || pixels == null) return; // stale render
        ImgPreview.Source = ToWriteableBitmap(pixels, pw, ph);
        TxtPreviewHint.Visibility = Visibility.Collapsed;
        UpdateCardChrome();
        ApplyPreviewZoom();
    }

    /// <summary>Card ring + print-edge overlay only exist when a card is shown.</summary>
    private void UpdateCardChrome()
    {
        var has = ImgPreview.Source != null;
        RctCardRing.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        RctPrintEdges.Visibility = has && ChkPrintEdges.IsChecked == true
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- photo ----------------

    private void BrowsePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Images|*.jpg;*.jpeg;*.png",
            Title = "Select staff photo"
        };
        if (dlg.ShowDialog() != true) return;
        _photoPath = dlg.FileName;
        _photoAddedAt = DateTime.Now;
        UpdatePhotoMeta();
        ProcessPhotoAsync(dlg.FileName);
        ScheduleDraftSave();
    }

    private void UpdatePhotoMeta()
    {
        if (_photoPath == null) { TxtPhotoName.Text = "No photo chosen"; TxtPhotoMeta.Text = ""; return; }
        TxtPhotoName.Text = Path.GetFileName(_photoPath);
        try
        {
            var size = new FileInfo(_photoPath).Length;
            var sizeText = size > 1024 * 1024 ? $"{size / 1048576.0:0.0} MB" : $"{size / 1024.0:0.0} KB";
            TxtPhotoMeta.Text = _photoAddedAt is { } t ? $"{sizeText} · added {t:HH:mm}" : sizeText;
        }
        catch { TxtPhotoMeta.Text = ""; }
    }

    private void UpdatePhotoThumb()
    {
        SKBitmap? bmp;
        lock (_photoLock) bmp = _windowImage;
        if (bmp == null) { ImgPhotoThumb.Source = null; return; }
        try
        {
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 80);
            using var ms = new MemoryStream();
            data.SaveTo(ms);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            ImgPhotoThumb.Source = bi;
        }
        catch { ImgPhotoThumb.Source = null; }
    }

    private BgMode CurrentBgMode => PosPanel.BgMode switch
    {
        "Model" => BgMode.Model, "Keep" => BgMode.Keep, _ => BgMode.PlainWhite
    };

    private string CurrentBgModeTag => PosPanel.BgMode;
    internal string BgModeTagForTest => CurrentBgModeTag;
    internal bool TestNavCollapsed => _navCollapsed;

    private void BgMode_Changed_Reprocess(string tag)
    {
        // Mode change reprocesses from the original file (cache makes repeat
        // modes cheap) and keeps the current nudge values.
        if (_restoringDraft || _photoPath == null || !IsLoaded) return;
        ProcessPhotoAsync(_photoPath, keepNudge: true);
    }

    private void SetBgModeFromTag(string tag) => PosPanel.SetBgMode(tag);

    private static int _photoBusy;

    /// <summary>Serializes photo jobs — the native pipeline is not re-entrant.</summary>
    private async void ProcessPhotoAsync(string path, bool keepNudge = false)
    {
        if (System.Threading.Interlocked.Exchange(ref _photoBusy, 1) == 1) return;
        try { await ProcessPhotoCoreAsync(path, keepNudge); }
        finally { _photoBusy = 0; }
    }

    private async Task ProcessPhotoCoreAsync(string path, bool keepNudge = false)
    {
        float keepZoom = _nudgeZoom, keepX = _nudgeX, keepY = _nudgeY;
        SetPhotoStatus("Processing photo (background removal)...");
        UpdateApproveButton();
        BtnSave.IsEnabled = false;
        PosPanel.IsEnabled = false;
        try
        {
            var mode = CurrentBgMode;
            var job = await Task.Run(() => _svc.ProcessPhoto(path, mode));
            // Continuations can land off the UI thread (tests, shutdown) — run all
            // UI work inside InvokeAsync so it always executes on the dispatcher.
            if (Dispatcher.HasShutdownStarted) { job.Cutout?.Dispose(); job.WindowImage?.Dispose(); return; }
            await Dispatcher.InvokeAsync(() =>
            {
                lock (_photoLock)
                {
                    _cutout?.Dispose(); _windowImage?.Dispose();
                    _cutout = job.Cutout;
                    _windowImage = job.WindowImage;
                    _autoTransform = job.AutoTransform ?? WindowTransform.Identity;
                }
                if (keepNudge)
                {
                    _nudgeZoom = keepZoom; _nudgeX = keepX; _nudgeY = keepY;
                }
                else
                {
                    _nudgeZoom = 1f; _nudgeX = 0; _nudgeY = 0;
                }
                PosPanel.SetState(_nudgeZoom, _nudgeX, _nudgeY);
                var bgNote = job.BgMethod switch
                {
                    "skipped-transparent" => "Background already transparent — removal skipped.",
                    "skipped-manual" => "Background removal off — photo used as-is.",
                    "plain-white" => "Plain-white background removed.",
                    "fallback" => "Background removal unavailable — photo used as-is.",
                    _ => null
                };
                SetPhotoStatus(string.Join(" ", new[] { bgNote, job.Warning ?? "Photo ready — check the preview, then Issue card." }
                    .Where(s => s != null)));
                PosPanel.IsEnabled = job.Cutout != null;
                UpdateApproveButton();
                UpdatePhotoThumb();
                UpdateFooterChips();
                SchedulePreview();
                ScheduleDraftSave();
            });
        }
        catch (Exception ex)
        {
            try
            {
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.Invoke(() => SetPhotoStatus($"Photo failed: {ex.Message}", isError: true));
            }
            catch { /* dispatcher already gone */ }
        }
    }

    // ---------------- photo position (PhotoPositionPanel + preview keys) ----------------

    /// <summary>Rebuilds the window image from auto-transform + nudge values.</summary>
    private void RebuildPhotoWindow()
    {
        if (_cutout == null || _autoTransform == null) return;
        lock (_photoLock)
        {
            if (_cutout == null) return;
            var t = new WindowTransform(
                _autoTransform.Scale * _nudgeZoom,
                _autoTransform.OffsetX + _nudgeX,
                _autoTransform.OffsetY + _nudgeY);
            _windowImage?.Dispose();
            _windowImage = CardService.ComposeWindow(_cutout, t);
        }
    }

    /// <summary>Shared tail for every nudge/zoom/offset change.</summary>
    private void PhotoAdjusted()
    {
        PosPanel.SetState(_nudgeZoom, _nudgeX, _nudgeY);
        UpdateApproveButton();
        UpdateFooterChips();
        SchedulePreview();
        ScheduleDraftSave();
    }

    /// <summary>Nudge the photo by (dx, dy) px — arrows call with 1, Shift+arrows with 10.</summary>
    public void NudgePhoto(int dx, int dy)
    {
        _nudgeX = Math.Clamp(_nudgeX + dx, -320, 320);
        _nudgeY = Math.Clamp(_nudgeY + dy, -400, 400);
        RebuildPhotoWindow();
        PhotoAdjusted();
    }

    /// <summary>Absolute offset commit from the numeric boxes (px).</summary>
    public void SetPhotoOffset(double x, double y)
    {
        _nudgeX = Math.Clamp((float)x, -320, 320);
        _nudgeY = Math.Clamp((float)y, -400, 400);
        RebuildPhotoWindow();
        PhotoAdjusted();
    }

    /// <summary>Zoom factor commit (existing slider range 0.4–3.0).</summary>
    public void SetPhotoZoom(double factor)
    {
        _nudgeZoom = Math.Clamp((float)factor, 0.4f, 3.0f);
        RebuildPhotoWindow();
        PhotoAdjusted();
    }

    /// <summary>Current nudge transform (zoom factor, x px, y px).</summary>
    public void GetNudge(out double zoom, out double x, out double y)
    {
        zoom = _nudgeZoom; x = _nudgeX; y = _nudgeY;
    }

    /// <summary>Arrow-key step: 1 px, or 10 px with Shift.</summary>
    public static int PhotoNudgeStep(ModifierKeys m)
        => (m & ModifierKeys.Shift) != 0 ? 10 : 1;

    /// <summary>Ctrl+0 / Reset: back to the auto-fit transform.</summary>
    public void ResetPhotoPosition()
    {
        _nudgeZoom = 1f; _nudgeX = 0; _nudgeY = 0;
        lock (_photoLock)
        {
            if (_cutout != null)
            {
                _windowImage?.Dispose();
                _windowImage = CardService.ComposeWindow(_cutout, _autoTransform);
            }
        }
        PhotoAdjusted();
    }

    private void WirePhotoPanel()
    {
        PosPanel.NudgeRequested += (dx, dy) => NudgePhoto(dx, dy);
        PosPanel.OffsetCommitted += SetPhotoOffset;
        PosPanel.ZoomChanged += SetPhotoZoom;
        PosPanel.ResetRequested += ResetPhotoPosition;
        PosPanel.BgModeChanged += BgMode_Changed_Reprocess;
        PosPanel.SetState(1, 0, 0);
    }

    private Employee? _uidDuplicate;
    internal Employee? UidDuplicate => _uidDuplicate;   // test seam (FIX 5)

    /// <summary>Issue card is enabled when details are valid and a photo is
    /// present. Photo approval is gone — issuing is the only approval step
    /// (Fix F-A); the tooltip carries the blocking reason (§6).</summary>
    internal void UpdateApproveButton()
    {
        ChkPhoto.Visibility = _cutout != null ? Visibility.Visible : Visibility.Collapsed;
        var f = GetForm();
        var detailsOk = f.name.Length >= 2 && Core.Uid.IsValid(f.uid)
            && CardOptions.IsKnownPosition(f.position) && Config.BloodGroups.Contains(f.blood);
        BtnSave.IsEnabled = _cutout != null && _uidDuplicate == null && detailsOk;
        // FIX 3: no blocked-note text in the footer — the Issue button's
        // tooltip carries the reason.
        BtnSave.ToolTip = _uidDuplicate != null
            ? "Employee ID already exists. Open the record to re-issue."
            : _cutout == null ? "Choose a photo to enable issuing"
            : !detailsOk ? "Complete the employee details to enable issuing"
            : "Issue card (Ctrl+Enter)";
    }

    // ---------------- New Card: validity, chips, output line ----------------

    /// <summary>"Card will be valid until dd/MM/yyyy · N months from print date".</summary>
    private void UpdateValidityLine()
    {
        if (DpPrintDate.SelectedDate is not DateTime dt)
        {
            RunValidityLead.Text = "";
            RunValidUntil.Text = "";
            RunValiditySep.Text = "";
            RunValidMonths.Text = "";
            return;
        }
        var printDate = DateOnly.FromDateTime(dt);
        var contract = SelectedContractLabel();
        var months = CardOptions.MonthsForContract(contract);
        var until = Validity.CalculateValidUntil(printDate, contract);
        RunValidityLead.Text = "Card will be valid until ";
        RunValidUntil.Text = until.ToString("dd/MM/yyyy");
        RunValiditySep.Text = " · ";
        RunValidMonths.Text = $"{months} months from print date";
    }

    private enum ChipState { Idle, Ok, Warn, Err }

    /// <summary>Footer chips are plain icon+text pairs (§6) — the chip colour
    /// now lives on the text and its icon, not a pill border.</summary>
    private void SetChip(Panel chip, TextBlock text, string label, ChipState state)
    {
        text.Text = label;
        var fg = state switch
        {
            ChipState.Ok => (Brush?)FindResource("SuccessBrush"),
            ChipState.Warn => (Brush?)FindResource("WarningBrush"),
            ChipState.Err => (Brush?)FindResource("ErrorBrush"),
            _ => (Brush?)FindResource("MutedBrush")
        };
        text.Foreground = fg;
        if (chip.Children.OfType<TextBlock>().FirstOrDefault(t => t != text) is TextBlock icon)
            icon.Foreground = fg;
    }

    private void UpdateFooterChips()
    {
        var f = GetForm();
        bool fieldsOk = f.name.Length >= 2 && Core.Uid.IsValid(f.uid)
            && CardOptions.IsKnownPosition(f.position) && Config.BloodGroups.Contains(f.blood);
        bool uidValid = Core.Uid.IsValid(f.uid);
        var dup = uidValid ? _uidDuplicate : null;
        bool uidNew = uidValid && dup == null;

        // Green only when every required field is valid AND the ID is new;
        // amber when the fields are fine but the ID already exists.
        SetChip(ChipDetails, TxtChipDetails, "Details complete",
            fieldsOk && uidNew ? ChipState.Ok : fieldsOk && dup != null ? ChipState.Warn : ChipState.Idle);
        // One truthful chip: green "is new", red "exists", grey otherwise.
        SetChip(ChipUidNew, TxtChipUidNew,
            dup != null ? "Employee ID exists" : "Employee ID is new",
            uidNew ? ChipState.Ok : dup != null ? ChipState.Err : ChipState.Idle);
        SetChip(ChipPhoto, TxtChipPhoto, "Photo ready",
            _cutout != null ? ChipState.Ok : ChipState.Idle);
    }

    /// <summary>"Saves image + PDF" when PDF is on in Settings, else "Saves image";
    /// the "change in Settings" link is always shown (§6).</summary>
    private void UpdateOutputLine()
    {
        RunSaves.Text = AppSettings.IncludePdf ? "Saves image + PDF · " : "Saves image · ";
        TxtPrintFormat.Text = AppSettings.IncludePdf
            ? "Print-quality image + PDF" : "Print-quality image";
    }

    // ---------------- editable card options (positions / validity rules) ----------------

    /// <summary>The two contract radios, in rule order (index = rule index).</summary>
    private IEnumerable<RadioButton> ContractRadios => new[] { RadContractA, RadContractB };

    /// <summary>Contract label stored on a record that matches no current rule
    /// (retired label) — the radios lock and this value round-trips.</summary>
    private string? _legacyContract;

    /// <summary>Label of the checked contract radio, or the locked legacy value.</summary>
    private string SelectedContractLabel()
    {
        var rb = ContractRadios.FirstOrDefault(r => r.IsChecked == true);
        if (rb != null && rb.Tag is int i && i < CardOptions.Rules.Count)
            return CardOptions.Rules[i].Label;
        return _legacyContract ?? "";
    }

    /// <summary>Radio content for one validity rule: name + duration.</summary>
    private static FrameworkElement BuildContractOptionUI(ValidityRule rule)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = rule.Label, FontSize = 13, FontWeight = FontWeights.Medium
        });
        sp.Children.Add(new TextBlock
        {
            Text = $"Valid {rule.Months} months", FontSize = 11,
            Foreground = (Brush)Application.Current.FindResource("MutedBrush")
        });
        return sp;
    }

    /// <summary>
    /// Points the contract radios at the current validity rules and selects
    /// <paramref name="storedLabel"/>. When the stored label is retired the
    /// radios are disabled and the legacy label is shown instead — old cards
    /// keep their contract until deliberately edited in the record dialog.
    /// </summary>
    private void ApplyContractOptions(string? storedLabel)
    {
        var rules = CardOptions.Rules;
        _legacyContract = null;
        PnlContractBox.IsEnabled = true;
        TxtContractLegacy.Visibility = Visibility.Collapsed;
        var radios = ContractRadios.ToList();
        for (var i = 0; i < radios.Count; i++)
        {
            var rb = radios[i];
            if (i < rules.Count)
            {
                rb.Visibility = Visibility.Visible;
                rb.Tag = i;
                rb.Content = BuildContractOptionUI(rules[i]);
                rb.IsChecked = storedLabel != null
                    && string.Equals(rules[i].Label, storedLabel, StringComparison.OrdinalIgnoreCase);
            }
            else rb.Visibility = Visibility.Collapsed;
        }
        if (storedLabel != null && !rules.Any(r =>
                string.Equals(r.Label, storedLabel, StringComparison.OrdinalIgnoreCase)))
        {
            // Any stored label that matches no current rule (retired or older
            // data) locks the radios and round-trips unchanged.
            _legacyContract = storedLabel;
            foreach (var rb in radios) rb.IsChecked = false;
            PnlContractBox.IsEnabled = false;
            TxtContractLegacy.Text =
                $"Contract type: {storedLabel} — no longer offered in Settings; " +
                "kept for this card.";
            TxtContractLegacy.Visibility = Visibility.Visible;
        }
        else if (!radios.Any(r => r.IsChecked == true) && rules.Count > 0)
        {
            radios[0].IsChecked = true;
        }
    }

    /// <summary>Position combo items for the current context; retired stored
    /// values are appended and the combo locks so the old label survives.</summary>
    private void ApplyPositionOptions(string? storedValue)
    {
        // Lock whenever the stored value isn't a current option (retired label
        // or older data) — the record keeps its value either way.
        var locked = !string.IsNullOrWhiteSpace(storedValue)
            && !CardOptions.IsCurrentPosition(storedValue);
        CmbPosition.ItemsSource = CardOptions.PositionOptionsFor(storedValue);
        CmbPosition.IsEnabled = !locked;
        CmbPosition.ToolTip = locked
            ? "This position is no longer offered in Settings — kept for this card."
            : null;
        if (!string.IsNullOrWhiteSpace(storedValue))
            CmbPosition.SelectedItem = storedValue;
        else if (CmbPosition.SelectedItem == null ||
                 !(CmbPosition.ItemsSource as IEnumerable<string>)!
                     .Contains(CmbPosition.SelectedItem as string ?? "",
                         StringComparer.OrdinalIgnoreCase))
            CmbPosition.SelectedIndex = 0;
    }

    /// <summary>Default contract label for a NEW card (never a retired value).</summary>
    private static string DefaultContractLabel()
    {
        var rules = CardOptions.Rules;
        var saved = AppSettings.DefaultContract;
        return rules.FirstOrDefault(r =>
            string.Equals(r.Label, saved, StringComparison.OrdinalIgnoreCase))?.Label
            ?? rules.FirstOrDefault()?.Label ?? "Permanent";
    }

    /// <summary>Re-applies option lists after Settings edits. Preserves the
    /// current selections when they are still valid.</summary>
    private void OnCardOptionsChanged()
    {
        if (_closed) return;
        // CardOptions can be mutated off the UI thread (tests, future callers) —
        // marshal before touching any control.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnCardOptionsChanged));
            return;
        }
        // New card (no employee): a selection that was just renamed/removed in
        // Settings falls back to the defaults rather than locking to the old label.
        var storedPos = _editingEmployee?.Position;
        var storedCt = _editingEmployee?.ContractType;
        var pos = CmbPosition.SelectedItem as string;
        var wasLockedPos = storedPos != null && !CardOptions.IsCurrentPosition(storedPos);
        ApplyPositionOptions(_editingEmployee == null ? null
            : wasLockedPos ? storedPos : pos);
        var ct = SelectedContractLabel();
        var wasLockedCt = _legacyContract != null;
        ApplyContractOptions(_editingEmployee == null ? DefaultContractLabel()
            : wasLockedCt ? _legacyContract : ct);
        if (PageSettings.Visibility == Visibility.Visible) RefreshTemplateSections();
        PopulateContractFilter();
        PopulateSetContractCombo();
        UpdateValidityLine();
        UpdateApproveButton();
    }

    // ---------------- New Card: draft ----------------

    private void SaveDraftNow()
    {
        if (!_shellReady || _popupWindow != null) return;
        var f = GetForm();
        NewCardDraft.Save(new NewCardDraft
        {
            Name = TxtName.Text.Trim(),
            Blood = f.blood,
            Position = f.position,
            Uid = new string(TxtUid.Text.Where(char.IsLetterOrDigit).ToArray()),
            Contract = f.contract,
            PrintDate = DpPrintDate.SelectedDate?.ToString("yyyy-MM-dd") ?? "",
            BgMode = CurrentBgModeTag,
            PhotoPath = _photoPath,
            Zoom = _nudgeZoom,
            OffsetX = _nudgeX,
            OffsetY = _nudgeY,
            SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
        });
        SetDraftNote($"Draft saved automatically {DateTime.Now:HH:mm}");
        if (_draftPending) { _draftPending = false; UpdateTitle(); }
    }

    // FIX 4: SaveDraft_Click + Ctrl+S removed — the draft timer autosaves.

    /// <summary>Draft note sits beside the header buttons; hidden when empty.</summary>
    private void SetDraftNote(string text)
    {
        TxtDraftNote.Text = text;
        PnlDraftNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Restores the autosaved draft after restart (fields + photo + nudges).</summary>
    private void RestoreDraft()
    {
        var d = NewCardDraft.Load();
        if (d == null) return;
        _restoringDraft = true;
        try
        {
            TxtName.Text = d.Name;
            if (Config.BloodGroups.Contains(d.Blood)) CmbBlood.SelectedItem = d.Blood;
            ApplyPositionOptions(CardOptions.IsCurrentPosition(d.Position) ? d.Position : null);
            TxtUid.Text = d.Uid;
            // Draft contract: select the matching rule; retired/unknown → default.
            ApplyContractOptions(CardOptions.IsCurrentContract(d.Contract) ? d.Contract : DefaultContractLabel());
            if (DateOnly.TryParse(d.PrintDate, out var pd))
                DpPrintDate.SelectedDate = pd.ToDateTime(TimeOnly.MinValue);
            SetBgModeFromTag(d.BgMode);
            _nudgeZoom = (float)d.Zoom; _nudgeX = (float)d.OffsetX; _nudgeY = (float)d.OffsetY;
            PosPanel.SetState(_nudgeZoom, _nudgeX, _nudgeY);

            if (!SkipDraftPhotoRestore && !string.IsNullOrWhiteSpace(d.PhotoPath) && File.Exists(d.PhotoPath))
            {
                _photoPath = d.PhotoPath;
                _photoAddedAt = null;
                UpdatePhotoMeta();
                ProcessPhotoAsync(d.PhotoPath, keepNudge: true);
            }
            else if (!string.IsNullOrWhiteSpace(d.PhotoPath))
            {
                SetPhotoStatus("Draft photo file is missing — choose the photo again.");
            }
            SetDraftNote($"Draft restored — saved {d.SavedAt}");
        }
        finally { _restoringDraft = false; }
    }

    /// <summary>Clear form: back to defaults and remove the saved draft.</summary>
    private void ClearForm_Click(object sender, RoutedEventArgs e) => ClearNewCardForm();

    private void ClearNewCardForm()
    {
        _restoringDraft = true;
        try
        {
            TxtName.Clear(); TxtUid.Clear();
            CmbBlood.SelectedItem = "N/A";
            ApplyPositionOptions(null);
            CmbPosition.SelectedIndex = 0;
            ApplyContractOptions(DefaultContractLabel());
            DpPrintDate.SelectedDate = DefaultPrintDateValue();
            SetBgModeFromTag(AppSettings.DefaultBgMode);
            _photoPath = null; _photoAddedAt = null;
            TxtPhotoName.Text = "No photo chosen"; TxtPhotoMeta.Text = "";
            ImgPhotoThumb.Source = null;
            lock (_photoLock)
            {
                _cutout?.Dispose(); _windowImage?.Dispose();
                _cutout = _windowImage = null;
            }
            UpdateApproveButton();
            PosPanel.IsEnabled = false;
            PosPanel.SetState(1, 0, 0);
            _nudgeZoom = 1f; _nudgeX = _nudgeY = 0;
            SetPhotoStatus("");
            TxtStatus.Text = "";
            _draftPending = false;
            _draftTimer.Stop();
            if (_popupWindow == null) NewCardDraft.Clear();
            SetDraftNote("");
            UpdateTitle();
        }
        finally { _restoringDraft = false; }
        UpdateUidStatus();
        UpdateValidityLine();
        UpdateFooterChips();
        SchedulePreview();
    }

    // ---------------- New Card: preview zoom, arrows, drag-drop ----------------

    /// <summary>Preview zoom (§5.4): Fit fits the card to the pane; −/+ step
    /// the zoom in 25 % increments on top of the fit scale.</summary>
    private void PreviewZoomFit_Click(object sender, RoutedEventArgs e)
    {
        _previewZoomFit = true;
        _previewZoom = 1.0;
        ApplyPreviewZoom();
    }

    private void PreviewZoomOut_Click(object sender, RoutedEventArgs e) => StepPreviewZoom(-0.25);
    private void PreviewZoomIn_Click(object sender, RoutedEventArgs e) => StepPreviewZoom(0.25);

    private void StepPreviewZoom(double delta)
    {
        if (_previewZoomFit) { _previewZoomFit = false; _previewZoom = 1.0; }
        _previewZoom = Math.Clamp(_previewZoom + delta, 0.25, 4.0);
        ApplyPreviewZoom();
    }

    /// <summary>"Show print edges" is preview-only — the saved PNG/PDF never change.</summary>
    private void PrintEdges_Changed(object sender, RoutedEventArgs e) => UpdateCardChrome();

    private void ApplyPreviewZoom()
    {
        if (ImgPreview?.Source == null) return;   // ImgPreview still null during InitializeComponent
        var w = PreviewArea.ActualWidth - 24;
        var h = PreviewArea.ActualHeight - 24;
        if (w <= 0 || h <= 0) { ImgPreview.Width = double.NaN; ImgPreview.Height = double.NaN; return; }
        var s = Math.Min(w / Config.CardWidth, h / Config.CardHeight)
                * (_previewZoomFit ? 1.0 : _previewZoom);
        ImgPreview.Width = Config.CardWidth * s;
        ImgPreview.Height = Config.CardHeight * s;
    }

    private void PreviewArea_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyPreviewZoom();

    /// <summary>FIX 2: when the preview header is too narrow for title +
    /// controls on one line, the controls drop to a second row — text is
    /// never clipped. Deferred so DesiredSize is measured after layout.</summary>
    private void PreviewHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() => UpdatePreviewHeaderWrap(), DispatcherPriority.Loaded);
    }

    private void UpdatePreviewHeaderWrap()
    {
        if (PnlPreviewHeader == null || PnlPreviewControls == null ||
            PnlPreviewTitle == null || PnlPreviewHeader.ActualWidth <= 0) return;
        var titleW = PnlPreviewTitle.DesiredSize.Width;
        var ctrlW = PnlPreviewControls.DesiredSize.Width;
        var avail = PnlPreviewHeader.ActualWidth - 40;   // Padding 20 left+right
        var wrap = titleW + ctrlW > avail - 8;
        if (wrap)
        {
            Grid.SetRow(PnlPreviewControls, 1);
            Grid.SetColumn(PnlPreviewControls, 0);
            Grid.SetColumnSpan(PnlPreviewControls, 2);
        }
        else
        {
            Grid.SetRow(PnlPreviewControls, 0);
            Grid.SetColumn(PnlPreviewControls, 1);
            Grid.SetColumnSpan(PnlPreviewControls, 1);
        }
    }

    /// <summary>Ctrl+wheel steps the preview zoom, same as the −/+ buttons.</summary>
    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        StepPreviewZoom(e.Delta > 0 ? 0.25 : -0.25);
        e.Handled = true;
    }

    /// <summary>Nested-scroll fix: DgBatch/LstRecords sit inside the page
    /// ScrollViewer and are measured with infinite height, so their inner
    /// ScrollViewer has nothing to scroll vertically. Forward the wheel to the
    /// page ScrollViewer unless the grid can still scroll its own rows.</summary>
    private void NestedGrid_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not FrameworkElement grid) return;
        var inner = VisualDescendants(grid).OfType<ScrollViewer>().FirstOrDefault();
        if (inner != null && inner.ScrollableHeight > 0.5)
        {
            var canScroll = e.Delta > 0
                ? inner.VerticalOffset > 0.5
                : inner.VerticalOffset + inner.ViewportHeight < inner.ScrollableHeight - 0.5;
            if (canScroll) return;
        }
        for (var cur = VisualTreeHelper.GetParent(grid); cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is ScrollViewer page && page.IsVisible)
            {
                e.Handled = true;
                page.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = grid
                });
                return;
            }
        }
    }

    /// <summary>Arrow keys move the photo 1 px; Shift+arrows 10 px.</summary>
    private void Preview_KeyDown(object sender, KeyEventArgs e)
    {
        var step = PhotoNudgeStep(Keyboard.Modifiers);
        var (dx, dy) = e.Key switch
        {
            Key.Left => (-step, 0), Key.Right => (step, 0),
            Key.Up => (0, -step), Key.Down => (0, step),
            _ => (0, 0)
        };
        if (dx == 0 && dy == 0) return;
        NudgePhoto(dx, dy);
        e.Handled = true;
    }

    private void Preview_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Preview_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            _photoPath = files[0];
            _photoAddedAt = DateTime.Now;
            UpdatePhotoMeta();
            ProcessPhotoAsync(files[0]);
            ScheduleDraftSave();
        }
    }

    // ---------------- shell: nav, menu, status bar, settings (Phase 2) ----------------

    private string _area = "newcard";
    private bool _draftPending;   // edits not yet written to the autosaved draft
    private bool _navCollapsed;
    private bool _navManual;
    private bool _shellReady;

    /// <summary>Area the operator is currently looking at.</summary>
    public string CurrentArea => _area;

    private void InitShell()
    {
        // Settings page initial values (parity plan §3)
        SetConfirmSwitch.IsChecked = AppSettings.ConfirmBeforeIssue;
        SetPdfSwitch.IsChecked = AppSettings.IncludePdf;
        TxtSaveFolderBox.Text = AppSettings.SaveFolder;
        TxtBackupFolderBox.Text = AppSettings.BackupFolder;
        // IsSelected in XAML raced ComboBox TextSearch during BAML load (crash.log
        // NRE); select the first item here instead — same default, safe timing.
        CmbContractFilter.SelectedIndex = 0;
        CmbValidityFilter.SelectedIndex = 0;
        CmbIssuedFilter.SelectedIndex = 0;
        PopulateContractFilter();
        PopulateSetContractCombo();
        SetBgCombo.SelectedIndex = AppSettings.DefaultBgMode switch
        {
            "Model" => 1, "Keep" => 2, _ => 0
        };
        // Print date: "today" or a fixed date (AppSettings.DefaultPrintDate).
        var fixedPd = AppSettings.FixedDefaultPrintDate;
        SetPrintDateCombo.SelectedIndex = fixedPd.HasValue ? 1 : 0;
        if (fixedPd.HasValue)
        {
            DpSetPrintDate.SelectedDate = fixedPd.Value.ToDateTime(TimeOnly.MinValue);
        }
        // New Card: contract + position defaults from Settings/options
        ApplyPositionOptions(null);
        ApplyContractOptions(DefaultContractLabel());
        SetBgModeFromTag(AppSettings.DefaultBgMode);
        WirePhotoPanel();
        UpdateApproveButton();
        UpdateOutputLine();
        UpdateStatusBar();
        UpdateTitle();
        ShowArea("newcard");
        _shellReady = true;
        RestoreDraft();
        UpdateValidityLine();
        UpdateFooterChips();
        UpdateUidStatus();
        RefreshBackupCard();
        RefreshTemplateSections();
        UpdateSettingsTocVisibility();
    }

    /// <summary>Switches the visible page + nav highlight. State is kept per page.</summary>
    public void ShowArea(string area)
    {
        _area = area;
        // FIX 3: TxtStatus is New-card form status only — it must not leak
        // stale messages onto the page when the user navigates away and back.
        if (area != "newcard") TxtStatus.Text = "";
        PageNewCard.Visibility = area == "newcard" ? Visibility.Visible : Visibility.Collapsed;
        PageBatch.Visibility = area == "batch" ? Visibility.Visible : Visibility.Collapsed;
        PageRecords.Visibility = area == "records" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = area == "settings" ? Visibility.Visible : Visibility.Collapsed;
        NavNewCard.IsChecked = area == "newcard";
        NavBatch.IsChecked = area == "batch";
        NavRecords.IsChecked = area == "records";
        NavSettings.IsChecked = area == "settings";
        UpdateTitle();
        UpdateBatchBadge();   // badge colour follows the Batch checked state
        if (area == "records")
        {
            RefreshRecords();
            // First open: the ScrollViewer was collapsed, so SizeChanged never
            // fired for this viewport — force a layout pass, then measure.
            Dispatcher.BeginInvoke(() =>
            {
                PageRecords.UpdateLayout();
                UpdateRecordsBodyHeight();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        if (area == "batch") UpdateBatchSummary();   // chips/progress reflect current rows on entry
        if (area == "settings")
        {
            RefreshBackupCard(); // S9 states reflect the newest backup on entry
            SettingsScroll.ScrollToTop();
            HighlightTocItem("SecIssuing");
        }
    }

    /// <summary>UX-pilot parity: the contents-list item for the section the
    /// user last jumped to gets a secondary pill + medium weight.</summary>
    private void HighlightTocItem(string tag)
    {
        if (PnlSettingsToc?.Child is not Panel panel) return;
        var active = (Brush)FindResource("SecondaryBrush");
        var activeFg = (Brush)FindResource("TextBrush");
        var inactiveFg = (Brush)FindResource("SecondaryTextBrush");
        foreach (var b in panel.Children.OfType<Button>())
        {
            var isActive = (b.Tag as string) == tag;
            b.Background = isActive ? active : Brushes.Transparent;
            b.Foreground = isActive ? activeFg : inactiveFg;
            b.FontWeight = isActive ? FontWeights.Medium : FontWeights.Normal;
        }
    }

    private void UpdateTitle()
    {
        if (_area != "batch")
        {
            Title = $"IDForge — {AreaLabel(_area)}" +
                (_area == "newcard" && _draftPending ? " • saving…" : "");
            return;
        }
        // Stored batch names already start with "Batch" — strip it so the title
        // reads "IDForge — Batch: 27/11/2026 20:30", not "Batch: Batch …".
        var name = BatchDisplayName;
        if (name.Equals("Batch", StringComparison.OrdinalIgnoreCase))
            name = "";
        else if (name.StartsWith("Batch ", StringComparison.OrdinalIgnoreCase))
            name = name[6..];
        Title = string.IsNullOrWhiteSpace(name)
            ? "IDForge — Batch" + (_draftPending ? " • saving…" : "")
            : $"IDForge — Batch: {name}" + (_draftPending ? " • saving…" : "");
    }

    private static string AreaLabel(string a) => a switch
    {
        "batch" => "Batch", "records" => "Records", "settings" => "Settings", _ => "New card"
    };

    private void ScheduleDraftSave()
    {
        // Popup mode: the form belongs to the Re-issue/Edit-card popup — its
        // contents must never overwrite the page's autosaved draft.
        if (!_shellReady || _restoringDraft || _popupWindow != null) return;
        if (!_draftPending) { _draftPending = true; UpdateTitle(); }
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    internal void UpdateStatusBar()
    {
        var emps = _svc?.Store.AllEmployees() ?? new List<Employee>();
        var count = emps.Count;
        // D4: "N cards on record · N expire this month" — expiry = latest
        // issue's ValidUntil falling inside the current Dhaka month.
        var today = Validity.TodayInDhaka();
        var expMonth = 0;
        if (_svc != null)
            foreach (var emp in emps)
            {
                var i = _svc.Store.LatestIssue(emp.Id);
                if (i != null && i.ValidUntil.Year == today.Year && i.ValidUntil.Month == today.Month)
                    expMonth++;
            }
        TxtStatusCount.Text =
            $"{count} card{(count == 1 ? "" : "s")} on record · {expMonth} expire{(expMonth == 1 ? "s" : "")} this month";
        TxtStatusBackup.Text = AppSettings.LastBackupAt is { } t
            ? $"Last backup {t:dd/MM/yyyy}" : "No backup yet";
        TxtLastBackup.Text = AppSettings.LastBackupAt is { } t2
            ? $"{t2:dd/MM/yyyy} at {t2:HH:mm}" : "Never";
        // The backup-age warning lives on the nav card (TxtBackupAgeWarn);
        // the status bar always shows the plain last-backup date (D4).
        var backupAge = AppSettings.LastBackupAt is { } lb ? (DateTime.Now - lb).Days : -1;
        var backupStale = backupAge < 0 || backupAge >= Messages.BackupAgeWarningDays;
        if (backupStale)
        {
            TxtBackupAgeWarn.Text = Messages.BackupAgeWarning(Math.Max(backupAge, 0));
            TxtBackupAgeWarn.Visibility = Visibility.Visible;
        }
        else
        {
            TxtBackupAgeWarn.Visibility = Visibility.Collapsed;
        }
        // §4.4/decision 8 + FIX 4: one build version everywhere; About moved
        // to the nav rail so the status bar is plain text, right-aligned.
        TxtStatusVersion.Text = $"IDForge {AppInfo.Version}";
        UpdateBatchBadge();
        var backupTip = AppSettings.LastBackupAt is { } bt
            ? $"Last backup {bt:dd/MM/yyyy} at {bt:HH:mm}\nClick to back up now (Ctrl+B)"
            : "Never backed up\nClick to back up now (Ctrl+B)";
        PnlBackupFull.ToolTip = backupTip;
        // Collapsed rail: icon only, single-line tooltip per spec.
        PnlBackupCompact.ToolTip = AppSettings.LastBackupAt is { } cb
            ? $"Last backup {cb:dd/MM/yyyy HH:mm}. Back up now"
            : "No backup yet. Back up now";
    }

    /// <summary>FIX 5: after any data-changing action (clear all, restore,
    /// delete, purge, backup) the UID field, footer chips, Issue button and
    /// the status-bar count must all reflect the new data — otherwise a
    /// duplicate verdict computed before the change stays on screen.</summary>
    private void RefreshDataDependentUi()
    {
        UpdateStatusBar();
        UpdateUidStatus();      // re-checks the UID and clears _uidDuplicate
        UpdateFooterChips();
        RefreshBackupCard();
    }

    /// <summary>Settings §3.4 status card + §3.5 deleted-records count.
    /// S9 states: green "backed up" under 15 days, amber "old"/"never".
    /// Age comes from the newest .idbackup file, falling back to
    /// AppSettings.LastBackupAt; a failed backup writes no file and does
    /// not move the age.</summary>
    internal void RefreshBackupCard()
    {
        if (BackupCard == null) return;

        FileInfo? newest = null;
        var dir = _svc.BackupDir;
        try
        {
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, "*.idbackup",
                             SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(f);
                    if (newest == null || fi.LastWriteTime > newest.LastWriteTime)
                        newest = fi;
                }
        }
        catch { }

        var lastAt = AppSettings.LastBackupAt;
        if (newest != null && (lastAt == null || newest.LastWriteTime > lastAt))
            lastAt = newest.LastWriteTime;

        var age = lastAt.HasValue ? DateTime.Now - lastAt.Value : (TimeSpan?)null;
        var backedUp = age.HasValue && age.Value.TotalDays < 15;

        if (backedUp)
        {
            var detail = $"Last backup {lastAt!.Value:dd/MM/yyyy} at {lastAt.Value:HH:mm}";
            try
            {
                if (newest != null)
                {
                    var info = _svc.InspectBackupFile(newest.FullName);
                    detail += $" · {info.RecordCount} card{(info.RecordCount == 1 ? "" : "s")}" +
                              $" · {newest.Length / 1048576.0:F1} MB";
                }
            }
            catch { }
            BackupCard.Background = (Brush)FindResource("SuccessTintBrush");
            BackupCard.BorderBrush = (Brush)FindResource("SuccessBrush");
            BackupIconBadge.Background = (Brush)FindResource("SuccessBrush");
            TxtBackupIcon.Foreground = (Brush)FindResource("WhiteBrush");
            TxtBackupHeadline.Text = "Your data is backed up";
            TxtBackupDetail.Text = detail;
        }
        else
        {
            BackupCard.Background = (Brush)FindResource("WarningTintBrush");
            BackupCard.BorderBrush = (Brush)FindResource("WarningBrush");
            BackupIconBadge.Background = (Brush)FindResource("WarningBrush");
            TxtBackupIcon.Foreground = (Brush)FindResource("WhiteBrush");
            if (age.HasValue)
            {
                var days = (int)Math.Floor(age.Value.TotalDays);
                TxtBackupHeadline.Text =
                    $"No backup for {days} day{(days == 1 ? "" : "s")}. Back up now to keep your data safe.";
                TxtBackupDetail.Text = "Nothing is backed up automatically.";
            }
            else
            {
                TxtBackupHeadline.Text = "No backup yet. Back up now to keep your data safe.";
                TxtBackupDetail.Text = "Nothing is backed up automatically.";
            }
        }

        var deleted = _svc.Store.DeletedEmployees().Count;
        TxtDeletedRecordsInfo.Text =
            $"Deleted cards are kept for 30 days and can be brought back. {deleted} record{(deleted == 1 ? "" : "s")} waiting.";
    }

    private void UpdateBatchBadge()
    {
        var n = _batchRows.Count;
        TxtNavBatchCount.Text = n.ToString();
        NavBatchBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Parity §4.3/decision 10: grey badge normally, blue when Batch is selected.
        if (NavBatch.IsChecked == true)
        {
            NavBatchBadge.Background = (Brush)FindResource("PrimaryBrush");
            NavBatchBadge.BorderThickness = new Thickness(0);
            TxtNavBatchCount.Foreground = (Brush)FindResource("WhiteBrush");
        }
        else
        {
            NavBatchBadge.Background = (Brush)FindResource("SecondaryBrush");
            NavBatchBadge.BorderBrush = (Brush)FindResource("BorderBrush");
            NavBatchBadge.BorderThickness = new Thickness(1);
            TxtNavBatchCount.Foreground = (Brush)FindResource("SecondaryTextBrush");
        }
        var review = _batchRows.Count(r => BatchRowHasContent(r) && r.Status is "NeedsReview" or "Draft" or "NeedsPhoto");
        NavBatch.ToolTip = _navCollapsed
            ? $"Batch — {(review > 0 ? $"{review} to review" : "nothing to review")} (Ctrl+2)"
            : $"Batch (Ctrl+2){(n > 0 ? $" — {n} row{(n == 1 ? "" : "s")}" : "")}";
    }

    internal void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateNewCardColumns();
        UpdateBatchToolbarLayout();
        UpdateBatchProgressLayout();
        UpdateSettingsTocVisibility();
        if (!_navManual && ActualWidth < 1100 != _navCollapsed)
            SetNavCollapsed(ActualWidth < 1100);
        else
            UpdateNavInset();
    }

    /// <summary>New-card print-date default (settings plan S11): the fixed
    /// date when one is set, otherwise today in Dhaka.</summary>
    private static DateTime DefaultPrintDateValue() =>
        AppSettings.FixedDefaultPrintDate is { } d
            ? d.ToDateTime(TimeOnly.MinValue)
            : Validity.TodayInDhaka().ToDateTime(TimeOnly.MinValue);

    /// <summary>Settings contents list (S2): 208 px column at ≥1000 px window
    /// width, hidden below — the sections then take the full width.</summary>
    private void UpdateSettingsTocVisibility()
    {
        if (PnlSettingsToc == null) return;
        var show = ActualWidth >= 1000;
        PnlSettingsToc.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ColSettingsToc.Width = show ? new GridLength(208) : new GridLength(0);
    }

    /// <summary>§2 responsive New card columns: ≥1280 px → form(360) ·
    /// preview(*) · photo(330); below → photo stacks under the form in the
    /// left column and the third column collapses to 0.</summary>
    private void UpdateNewCardColumns()
    {
        if (ColsNewCard == null || PnlPhotoBody == null) return;
        var wide = ActualWidth >= 1280;
        // Move the photo CONTENT, never the ScrollViewer — nesting ScrollPhoto
        // inside ScrollLeft's ScrollViewer at narrow widths caused an infinite
        // WPF layout cycle that starved the dispatcher.
        if (wide)
        {
            if (PnlPhotoBody.Parent != ScrollPhoto)
            {
                (PnlPhotoBody.Parent as Panel)?.Children.Remove(PnlPhotoBody);
                ScrollPhoto.Content = PnlPhotoBody;
            }
        }
        else if (PnlPhotoBody.Parent != HostPhotoNarrow)
        {
            ScrollPhoto.Content = null;
            HostPhotoNarrow.Children.Add(PnlPhotoBody);
        }
        ColsNewCard.ColumnDefinitions[2].Width = new GridLength(wide ? 330 : 0);
    }

    /// <summary>Content inset = rail width when the rail pushes (wide windows,
    /// or collapsed anywhere); below 1100 px an expanded rail overlays the
    /// pages, so the inset stays at the collapsed 56 px.</summary>
    private void UpdateNavInset()
    {
        var railW = _navCollapsed ? 56.0 : 208.0;
        PagesHost.Margin = new Thickness(ActualWidth < 1100 ? 56 : railW, 0, 0, 0);
    }

    /// <summary>Single collapse path used by auto-collapse AND the nav toggle —
    /// the menu toggle used to set NavCol.Width directly, leaving labels and the
    /// full backup panel visible (and clipped) at rail width.</summary>
    internal void SetNavCollapsed(bool collapsed)
    {
        _navCollapsed = collapsed;
        NavCol.Width = collapsed ? 56 : 208;
        UpdateNavInset();
        foreach (var name in new[] { "NavLblNewCard", "NavKeyNewCard", "NavLblBatch", "NavKeyBatch",
                     "NavLblRecords", "NavKeyRecords", "NavLblSettings", "NavKeySettings",
                     "NavLblHelp", "NavKeyHelp", "NavLblAbout",
                     "LblIssueCards", "LblManage" })
        {
            if (FindName(name) is FrameworkElement fe) fe.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }
        // Collapsed: 40 px icon buttons centred in the 56 px rail — the label
        // and shortcut texts are hidden above, so the content grid shrinks to
        // the 20 px icon column and centres in the button.
        foreach (var (rb, pnl) in new (Control, FrameworkElement)[]
                 { (NavNewCard, NavPnlNewCard), (NavBatch, NavPnlBatch),
                   (NavRecords, NavPnlRecords), (NavSettings, NavPnlSettings),
                   (NavHelp, NavPnlHelp), (NavAbout, NavPnlAbout) })
        {
            if (collapsed)
            {
                rb.Width = 40; rb.Height = 36;
                rb.HorizontalAlignment = HorizontalAlignment.Center;
                rb.Padding = new Thickness(0);
                pnl.Width = 20;
                pnl.HorizontalAlignment = HorizontalAlignment.Center;
                pnl.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
                rb.ClearValue(FrameworkElement.WidthProperty);
                rb.ClearValue(FrameworkElement.HeightProperty);
                rb.HorizontalAlignment = HorizontalAlignment.Stretch;
                rb.Padding = new Thickness(12, 0, 12, 0);
                pnl.ClearValue(FrameworkElement.WidthProperty);
                pnl.HorizontalAlignment = HorizontalAlignment.Stretch;
                pnl.VerticalAlignment = VerticalAlignment.Stretch;
            }
        }
        // Badge sits beside the label expanded, on the icon's top-right
        // corner collapsed; hidden only at zero rows.
        NavBatchBadge.Margin = collapsed ? new Thickness(0, 0, -2, 24) : new Thickness(8, 0, 0, 0);
        NavBatchBadge.VerticalAlignment = collapsed ? VerticalAlignment.Top : VerticalAlignment.Center;
        NavBatchBadge.HorizontalAlignment = collapsed ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        // Section headings hide; thin dividers mark the groups instead.
        foreach (var name in new[] { "DvdIssueCards", "DvdManage" })
            if (FindName(name) is FrameworkElement dv) dv.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        PnlBackupFull.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        PnlBackupCompact.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        // Rail toggle: « collapse when expanded, » expand when collapsed;
        // centred in the 56 px rail, right-aligned in the 208 px rail.
        BtnNavToggle.Content = collapsed ? "\uF054" : "\uF053";
        BtnNavToggle.ToolTip = collapsed ? "Expand navigation" : "Collapse navigation";
        BtnNavToggle.HorizontalAlignment = collapsed
            ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        BtnNavToggle.Margin = collapsed ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 12, 4);
    }

    /// <summary>FIX 3: the only nav toggle now that the menu bar is gone —
    /// manual choice wins over auto-collapse until the next resize rule.</summary>
    private void NavToggle_Click(object sender, RoutedEventArgs e)
    {
        _navManual = true;
        SetNavCollapsed(!_navCollapsed);
    }

    /// <summary>True while a grid cell editor/combo has focus — batch editing
    /// shortcuts must not hijack keys typed into a cell.</summary>
    private static bool BatchEditFocus()
        => Keyboard.FocusedElement is TextBoxBase or ComboBox;

    /// <summary>Area shortcuts + New Card editing shortcuts. Returns true when handled.</summary>
    public bool TryHandleShortcut(Key key, ModifierKeys modifiers)
    {
        bool ctrl = modifiers.HasFlag(ModifierKeys.Control);
        bool shift = modifiers.HasFlag(ModifierKeys.Shift);
        if (!ctrl || modifiers.HasFlag(ModifierKeys.Alt) || modifiers.HasFlag(ModifierKeys.Windows))
            return false;
        var inNewCard = _area == "newcard";
        switch (key)
        {
            case Key.D1: ShowArea("newcard"); break;
            case Key.D2: ShowArea("batch"); break;
            case Key.D3: ShowArea("records"); break;
            case Key.OemComma: ShowArea("settings"); break;
            case Key.B when !shift: NavBackup_Click(this, null!); break;
            case Key.F when _area == "records" && !shift:
                TxtSearch.Focus(); TxtSearch.SelectAll(); break;
            case Key.F when _area == "batch" && !shift:
                TxtBatchSearch.Focus(); TxtBatchSearch.SelectAll(); break;
            case Key.N when _area == "batch" && !shift:
                if (!BatchEditFocus()) BatchAddRow_Click(this, null!); break;
            case Key.D when _area == "batch" && !shift:
                if (!BatchEditFocus()) BatchDupRow_Click(this, null!); break;
            case Key.V when _area == "batch" && !shift:
                if (!BatchEditFocus()) BatchPaste_Click(this, null!); break;
            case Key.R when _area == "batch" && !shift:
                if (BtnReview.IsEnabled) BatchReview_Click(this, null!); break;
            case Key.I when _area == "batch" && shift:
                if (BtnIssueBatch.IsEnabled) BtnIssueBatch_Click(this, null!); break;
            case Key.P when _area == "records" && !shift:
                if (BtnReprint.IsEnabled) Reprint_Click(this, null!); break;
            case Key.R when _area == "records" && shift:
                if (BtnReissue.IsEnabled) Reissue_Click(this, null!); break;
            case Key.O when inNewCard && !shift: BrowsePhoto_Click(this, null!); break;
            case Key.D0 when inNewCard && !shift:
            case Key.NumPad0 when inNewCard && !shift: ResetPhotoPosition(); break;
            // FIX 4: Ctrl+S draft binding removed — autosave covers it.
            case Key.Enter when inNewCard && !shift: Save_Click(this, null!); break;
            default: return false;
        }
        return true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (TryHandleAppKey(e.Key)) { e.Handled = true; return; }
        if (_area == "batch" && Keyboard.FocusedElement is not TextBoxBase and not ComboBox)
        {
            if (e.Key == Key.F5) { StartBatch_Click(this, null!); e.Handled = true; return; }
            if (e.Key == Key.Delete && DgBatch.SelectedItem is BatchRow)
            {
                BatchDelRow_Click(this, null!); e.Handled = true; return;
            }
        }
        if (_area == "records" && Keyboard.FocusedElement is not TextBoxBase and not ComboBox)
        {
            if (e.Key == Key.F2 && BtnEditRec.IsEnabled)
            { EditRecord_Click(this, null!); e.Handled = true; return; }
            if (e.Key == Key.Delete && BtnDeleteRec.IsEnabled)
            { DeleteRecord_Click(this, null!); e.Handled = true; return; }
        }
        if (TryHandleShortcut(e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    internal bool TryHandleAppKey(Key key)
    {
        if (key == Key.F1)
        {
            ShowHelp();
            return true;
        }
        return false;
    }

    /// <summary>FIX 4: Help lives in the nav rail; F1 opens the same window.
    /// Modeless (help shouldn't block work) and single-instance.</summary>
    private IDForge.Dialogs.HelpWindow? _helpWindow;

    private void ShowHelp()
    {
        if (_helpWindow is { IsLoaded: true })
        {
            _helpWindow.Activate();
            return;
        }
        _helpWindow = new IDForge.Dialogs.HelpWindow { Owner = this };
        _helpWindow.Closed += (_, _) => _helpWindow = null;
        _helpWindow.Show();
    }

    private void NavNewCard_Click(object sender, RoutedEventArgs e) => ShowArea("newcard");
    private void NavBatch_Click(object sender, RoutedEventArgs e) => ShowArea("batch");
    private void NavRecords_Click(object sender, RoutedEventArgs e) => ShowArea("records");
    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowArea("settings");
    private void NavHelp_Click(object sender, RoutedEventArgs e) => ShowHelp();
    private void NavAbout_Click(object sender, RoutedEventArgs e) => BuildAboutDialog().ShowDialog();
    private void GoSettings_Click(object sender, RoutedEventArgs e) => ShowArea("settings");

    /// <summary>
    /// Single backup path used by the nav card, Tools menu, and Ctrl+B:
    /// silent backup + transient status-bar message.
    /// </summary>
    public string BackupNow()
    {
        // One backup format everywhere: .idbackup zip with photos + card
        // images, written to the backup folder without a file dialog.
        string path;
        var i = 0;
        do
        {
            path = Path.Combine(_svc.BackupDir,
                $"idforge_{DateTime.Now:yyyyMMdd_HHmmss}{(i == 0 ? "" : $"_{i}")}.idbackup");
            i++;
        } while (File.Exists(path));
        var info = _svc.BackupToFile(path, includeCardImages: true);
        AppSettings.LastBackupAt = DateTime.Now;
        RefreshDataDependentUi();
        // FIX 2: file name only (never a bare "0 cards"); the count appears
        // only when there is something to count.
        var msg = $"Backup saved: {Path.GetFileName(path)}" +
                  (info.RecordCount > 0 ? $" — {info.RecordCount} card{(info.RecordCount == 1 ? "" : "s")}" : "");
        ShowStatusMessage(msg, folderPath: Path.GetDirectoryName(path));
        return msg;
    }

    internal string BackupNowSafe()
    {
        try { return BackupNow(); }
        catch (Exception ex)
        {
            ShowStatusMessage($"Backup failed: {ex.Message}", isError: true);
            return $"Backup failed: {ex.Message}";
        }
    }

    private readonly DispatcherTimer _spinnerTimer;
    private bool _batchSpinning;

    /// <summary>Rotates the status-pill icons of rows that are Processing/Approved (§2.7).</summary>
    internal void SpinBatchIcons()
    {
        foreach (var tb in VisualDescendants(DgBatch).OfType<TextBlock>()
                     .Where(t => (t.Tag as string) == "BatchSpinner"))
        {
            // RotateTransforms inside a DataTemplate are frozen (read-only);
            // replace with a per-instance one before animating.
            var rt = tb.RenderTransform as RotateTransform;
            if (rt == null || rt.IsFrozen)
            {
                rt = new RotateTransform(0, 4.5, 4.5);
                tb.RenderTransform = rt;
            }
            if (tb.DataContext is BatchRow { StatusPillSpinning: true })
                rt.Angle = (rt.Angle + 24) % 360;
            else
                rt.Angle = 0;
        }
        var srt = TxtStatusSpinner?.RenderTransform as RotateTransform;
        if (TxtStatusSpinner != null && (srt == null || srt.IsFrozen))
        {
            srt = new RotateTransform(0, 4.5, 4.5);
            TxtStatusSpinner.RenderTransform = srt;
        }
        if (srt != null)
            srt.Angle = PnlStatusPhotos.IsVisible
                ? (srt.Angle + 36) % 360 : 0;
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in VisualDescendants(child)) yield return d;
        }
    }

    private DispatcherTimer? _statusMsgTimer;
    private string? _statusMsgFolder;

    /// <summary>Transient action-result message in the status bar. Success
    /// auto-hides after 6 s; errors persist until closed. When the message
    /// refers to a folder, an "Open folder" link is offered instead of
    /// printing the path as text (FIX 2).</summary>
    private void ShowStatusMessage(string msg, bool isError = false, string? folderPath = null,
        bool openSettings = false, bool checkIcon = false, TimeSpan? duration = null)
    {
        TxtStatusMsg.Text = msg;
        TxtStatusMsg.Foreground = (Brush)FindResource(isError ? "ErrorBrush" : "SuccessBrush");
        TxtStatusMsgIcon.Visibility = checkIcon ? Visibility.Visible : Visibility.Collapsed;
        _statusMsgFolder = folderPath;
        BtnStatusMsgFolder.Visibility = folderPath != null ? Visibility.Visible : Visibility.Collapsed;
        BtnStatusMsgSettings.Visibility = openSettings ? Visibility.Visible : Visibility.Collapsed;
        BtnStatusMsgClose.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;
        PnlStatusMsg.Visibility = Visibility.Visible;
        _statusMsgTimer?.Stop();
        if (!isError)
        {
            _statusMsgTimer = new DispatcherTimer { Interval = duration ?? TimeSpan.FromSeconds(6) };
            _statusMsgTimer.Tick += (_, _) => { PnlStatusMsg.Visibility = Visibility.Collapsed; _statusMsgTimer!.Stop(); };
            _statusMsgTimer.Start();
        }
    }

    private void StatusMsgFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_statusMsgFolder == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            { FileName = _statusMsgFolder, UseShellExecute = true });
        }
        catch { }
    }

    private void StatusMsgSettings_Click(object sender, RoutedEventArgs e) => ShowArea("settings");

    private void StatusMsgClose_Click(object sender, RoutedEventArgs e)
    {
        _statusMsgTimer?.Stop();
        PnlStatusMsg.Visibility = Visibility.Collapsed;
    }

    public void NavBackup_Click(object sender, RoutedEventArgs e) => BackupNowSafe();

    // ---------------- settings page (parity plan §3–§5) ----------------

    /// <summary>S15/S16: every change saves at once and the status bar shows
    /// "Setting saved: &lt;name&gt; — On/Off" for 3 seconds.</summary>
    private void ShowSettingSaved(string name, bool? onOff = null)
    {
        var state = onOff.HasValue ? (onOff.Value ? " — On" : " — Off") : "";
        ShowStatusMessage($"Setting saved: {name}{state}", checkIcon: true,
            duration: TimeSpan.FromSeconds(3));
    }

    private void SettingSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_shellReady || sender is not ToggleButton tb) return;
        switch (tb.Name)
        {
            case "SetConfirmSwitch":
                AppSettings.ConfirmBeforeIssue = tb.IsChecked == true;
                ShowSettingSaved("Ask me to confirm before issuing a card", tb.IsChecked == true);
                break;
            case "SetPdfSwitch":
                AppSettings.IncludePdf = tb.IsChecked == true;
                UpdateOutputLine();
                ShowSettingSaved("Also save a PDF", tb.IsChecked == true);
                break;
        }
    }

    private void SettingCombo_Changed(object sender, RoutedEventArgs e)
    {
        if (!_shellReady) return;
        switch (sender)
        {
            case ComboBox { Name: "SetContractCombo" } c
                when c.SelectedItem is ComboBoxItem { Tag: string tag }:
                AppSettings.DefaultContract = tag;
                ShowSettingSaved("Contract type");
                break;
            case ComboBox { Name: "SetBgCombo" } c
                when c.SelectedItem is ComboBoxItem { Tag: string tag }:
                AppSettings.DefaultBgMode = tag;
                ShowSettingSaved("Photo background");
                break;
            case DatePicker { Name: "DpSetPrintDate" } dp
                when SetPrintDateCombo.SelectedIndex == 1:
                if (dp.SelectedDate is DateTime d)
                {
                    AppSettings.DefaultPrintDate = DateOnly.FromDateTime(d).ToString("yyyy-MM-dd");
                    ShowSettingSaved("Print date");
                }
                break;
        }
    }

    private void PrintDateMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox c || c.Name != "SetPrintDateCombo") return;
        var fixedMode = c.SelectedIndex == 1;
        DpSetPrintDate.Visibility = fixedMode ? Visibility.Visible : Visibility.Collapsed;
        if (!_shellReady) return;
        if (!fixedMode)
        {
            AppSettings.DefaultPrintDate = "today";
            ShowSettingSaved("Print date");
        }
        else if (DpSetPrintDate.SelectedDate == null)
        {
            DpSetPrintDate.SelectedDate = Validity.TodayInDhaka().ToDateTime(TimeOnly.MinValue);
        }
    }

    // ---------------- Templates settings section (positions / validity / templates) ----------------

    /// <summary>Records-filter contract combo: "Any" + every known label
    /// (current rules and retired ones, so old records stay filterable).</summary>
    private void PopulateContractFilter()
    {
        var sel = CmbContractFilter.SelectedItem as ComboBoxItem;
        var selTag = sel?.Tag as string;
        CmbContractFilter.Items.Clear();
        CmbContractFilter.Items.Add(new ComboBoxItem { Content = "Contract: Any", Tag = (string?)null });
        foreach (var label in CardOptions.Rules.Select(r => r.Label))
            CmbContractFilter.Items.Add(new ComboBoxItem { Content = label, Tag = label });
        // Retired labels stay filterable — old records keep the old text.
        foreach (var r in CardOptions.RetiredContractLabels)
            if (!CardOptions.Rules.Any(x => string.Equals(x.Label, r, StringComparison.OrdinalIgnoreCase)))
                CmbContractFilter.Items.Add(new ComboBoxItem { Content = $"{r} (old)", Tag = r });
        CmbContractFilter.SelectedItem = CmbContractFilter.Items
            .OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == selTag)
            ?? CmbContractFilter.Items[0];
    }

    /// <summary>Settings "Contract type" default combo — one item per rule.</summary>
    private void PopulateSetContractCombo()
    {
        var sel = AppSettings.DefaultContract;
        SetContractCombo.Items.Clear();
        foreach (var rule in CardOptions.Rules)
        {
            SetContractCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{rule.Label} — {rule.Months} months",
                Tag = rule.Label
            });
        }
        var match = SetContractCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, sel, StringComparison.OrdinalIgnoreCase));
        SetContractCombo.SelectedItem = match ?? (SetContractCombo.Items.Count > 0 ? SetContractCombo.Items[0] : null);
    }

    /// <summary>Rebuilds the Templates section rows (templates, positions,
    /// validity rules). Called on init and whenever CardOptions changes.</summary>
    private void RefreshTemplateSections()
    {
        BuildTemplateRows();
        BuildPositionRows();
        BuildValidityRows();
    }

    private void BuildTemplateRows()
    {
        PnlTemplates.Children.Clear();
        var activeId = CardOptions.ActiveTemplateId;
        foreach (var t in CardOptions.Templates)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameLine = new StackPanel { Orientation = Orientation.Horizontal };
            nameLine.Children.Add(new TextBlock
            {
                Text = t.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center
            });
            if (t.Id == activeId)
                nameLine.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0),
                    Background = (Brush)FindResource("SecondaryBrush"),
                    Child = new TextBlock { Text = "In use", FontSize = 10,
                        Foreground = (Brush)FindResource("SecondaryTextBrush") }
                });
            if (t.IsBuiltIn)
                nameLine.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0),
                    Background = (Brush)FindResource("PanelLightBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = "Built-in", FontSize = 10,
                        Foreground = (Brush)FindResource("MutedBrush") }
                });
            info.Children.Add(nameLine);
            info.Children.Add(new TextBlock
            {
                Text = t.IsBuiltIn ? "Ships with the app" : "Custom design (uses default layout for now)",
                FontSize = 11, Foreground = (Brush)FindResource("MutedBrush")
            });
            row.Children.Add(info);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center
            };
            if (t.Id != activeId)
                btns.Children.Add(SettingsMiniButton("Set as default", () => CardOptions.SetActiveTemplate(t.Id)));
            if (!t.IsBuiltIn)
            {
                btns.Children.Add(SettingsMiniButton("Rename", () => RenameTemplatePrompt(t)));
                btns.Children.Add(SettingsMiniButton("Delete", () => DeleteTemplatePrompt(t), danger: true));
            }
            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);
            PnlTemplates.Children.Add(row);
        }
    }

    private void BuildPositionRows()
    {
        PnlPositions.Children.Clear();
        var positions = CardOptions.Positions.ToList();
        for (var i = 0; i < positions.Count; i++)
        {
            var label = positions[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new TextBox
            {
                Text = label, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Edit the name — press Enter or leave the field to save"
            };
            var original = label;
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { SavePositionRename(box, original); e.Handled = true; }
            };
            box.LostFocus += (_, _) => SavePositionRename(box, original);
            row.Children.Add(box);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            btns.Children.Add(SettingsIconButton("\uF077", "Move up", () =>
                CardOptions.MovePosition(label, -1), enabled: i > 0));
            btns.Children.Add(SettingsIconButton("\uF078", "Move down", () =>
                CardOptions.MovePosition(label, +1), enabled: i < positions.Count - 1));
            btns.Children.Add(SettingsIconButton("\uF2ED", "Remove", () =>
                DeletePositionPrompt(label), enabled: positions.Count > 1));
            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);
            PnlPositions.Children.Add(row);
        }
    }

    private void BuildValidityRows()
    {
        PnlValidityRules.Children.Clear();
        var rules = CardOptions.Rules;
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameBox = new TextBox
            {
                Text = rule.Label, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Contract type name shown on the card"
            };
            var monthsBox = new TextBox
            {
                Text = rule.Months.ToString(), Width = 90, Height = 30,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Validity in months (12 = one year)"
            };
            var caption = new TextBlock
            {
                FontSize = 11, Foreground = (Brush)FindResource("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Text = DurationCaption(rule.Months)
            };
            nameBox.LostFocus += (_, _) => SaveValidityRule(i, nameBox.Text, monthsBox.Text);
            monthsBox.LostFocus += (_, _) => SaveValidityRule(i, nameBox.Text, monthsBox.Text);
            nameBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { SaveValidityRule(i, nameBox.Text, monthsBox.Text); e.Handled = true; }
            };
            monthsBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { SaveValidityRule(i, nameBox.Text, monthsBox.Text); e.Handled = true; }
            };
            row.Children.Add(nameBox);
            Grid.SetColumn(monthsBox, 1);
            monthsBox.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(monthsBox);
            Grid.SetColumn(caption, 2);
            row.Children.Add(caption);
            PnlValidityRules.Children.Add(row);
        }
        PnlValidityRules.Children.Add(new TextBlock
        {
            Text = "Tip: cards already issued keep their printed validity — changes apply to new issues only.",
            FontSize = 11, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap
        });
    }

    private static string DurationCaption(int months)
    {
        if (months % 12 == 0) return months == 12 ? "= 1 year" : $"= {months / 12} years";
        if (months > 12 && months % 12 != 0)
            return $"= {months / 12} yr {months % 12} mo";
        return "";
    }

    private Button SettingsMiniButton(string text, Action onClick, bool danger = false)
    {
        var b = new Button
        {
            Content = text, Height = 28, Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(6, 0, 0, 0),
            Style = (Style)FindResource(danger ? "DestructiveOutlineButton" : "SecondaryButton")
        };
        if (danger) b.Foreground = (Brush)FindResource("ErrorBrush");
        b.Click += (_, _) => onClick();
        return b;
    }

    private Button SettingsIconButton(string icon, string tip, Action onClick, bool enabled = true)
    {
        var b = new Button
        {
            Content = icon, Width = 30, Height = 30, Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12,
            Style = (Style)FindResource("SecondaryButton"),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = tip, IsEnabled = enabled
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void SavePositionRename(TextBox box, string original)
    {
        var value = (box.Text ?? "").Trim();
        if (value.Length == 0 || value == original) { box.Text = original; return; }
        CardOptions.RenamePosition(original, value);
        if (box.Text != value) box.Text = value;
    }

    private void SaveValidityRule(int index, string label, string monthsText)
    {
        var months = int.TryParse(monthsText, out var m) && m is >= 1 and <= 120
            ? m : CardOptions.Rules[index].Months;
        CardOptions.SetValidityRule(index, label, months);
    }

    private void PositionAdd_Click(object sender, RoutedEventArgs e)
    {
        var label = TxtNewPosition.Text.Trim();
        if (label.Length == 0) return;
        CardOptions.AddPosition(label);
        TxtNewPosition.Clear();
        TxtNewPosition.Focus();
    }

    private void DeletePositionPrompt(string label)
    {
        var r = IDForge.Dialogs.AppDialog.Confirm(this, "Remove position", "Remove position",
            $"Remove \"{label}\" from the position options?\n\n" +
            "Cards that already use it keep the old label — it stays valid for them but won't be offered for new cards.",
            "Remove", destructive: true);
        if (r) CardOptions.RemovePosition(label);
    }

    private void RenameTemplatePrompt(CardTemplateEntry t)
    {
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = this, Title = "Rename template", Heading = "Rename template", Width = 380
        };
        var box = new TextBox { Text = t.Name, Width = 280 };
        var form = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        form.Children.Add(new TextBlock { Text = "Template name" });
        form.Children.Add(box);
        dlg.SetBody(form);
        var ok = dlg.AddButton("Rename", isDefault: true);
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        ok.Click += (_, _) => { CardOptions.RenameTemplate(t.Id, box.Text); dlg.CloseWith(true); };
        dlg.ShowDialog();
    }

    private void DeleteTemplatePrompt(CardTemplateEntry t)
    {
        var r = IDForge.Dialogs.AppDialog.Confirm(this, "Delete template", "Delete template",
            $"Delete template \"{t.Name}\"? This can't be undone.", "Delete", destructive: true);
        if (r) CardOptions.RemoveTemplate(t.Id);
    }

    private void TemplateAdd_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtNewTemplateName.Text.Trim();
        CardOptions.AddTemplate(name);
        TxtNewTemplateName.Clear();
        TxtNewTemplateName.Focus();
    }

    /// <summary>Contents list (S2): scroll the matching section into view.</summary>
    private void TocScroll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name } &&
            FindName(name) is FrameworkElement target)
        {
            HighlightTocItem(name);
            // BringIntoView only scrolls the minimum distance — a header that
            // is already peeking at the viewport bottom wouldn't move. Align
            // the section header to the top of the scroll area instead;
            // ScrollToVerticalOffset clamps at ScrollableHeight for the last
            // section.
            if (SettingsScroll.Content is UIElement content)
            {
                var y = target.TranslatePoint(new Point(0, 0), content).Y;
                SettingsScroll.ScrollToVerticalOffset(Math.Max(0, y - 12));
            }
        }
    }

    /// <summary>Plan §3.4.1 folder rules, shared by "Backup folder" and
    /// "Save cards to": empty → default; typed path must exist and be
    /// writable or the error line shows and the previous path stays.</summary>
    private void FolderBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_shellReady || sender is not TextBox box) return;
        var isBackup = box.Name == "TxtBackupFolderBox";
        var fallback = isBackup ? AppSettings.DefaultBackupFolder : AppSettings.DefaultSaveFolder;
        var errorLine = isBackup ? TxtBackupFolderError : TxtSaveFolderError;
        var text = string.IsNullOrWhiteSpace(box.Text) ? fallback : box.Text.Trim();
        box.Text = text;
        errorLine.Visibility = Visibility.Collapsed;
        if (!IsWritableDir(text))
        {
            // The field's own default may not exist yet — create it once.
            if (text == fallback)
            {
                try { Directory.CreateDirectory(text); } catch { }
            }
            if (!IsWritableDir(text))
            {
                errorLine.Visibility = Visibility.Visible;
                box.Text = isBackup ? AppSettings.BackupFolder : AppSettings.SaveFolder;
                return;
            }
        }
        if (isBackup) AppSettings.BackupFolder = text; else AppSettings.SaveFolder = text;
        ShowSettingSaved(isBackup ? "Backup folder" : "Save cards to");
    }

    private void BrowseSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose where new cards are saved",
            FolderName = AppSettings.SaveFolder
        };
        if (dlg.ShowDialog(this) == true)
        {
            AppSettings.SaveFolder = dlg.FolderName;
            TxtSaveFolderBox.Text = dlg.FolderName;
            TxtSaveFolderError.Visibility = Visibility.Collapsed;
            ShowSettingSaved("Save cards to");
        }
    }

    private void OpenSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = AppSettings.SaveFolder;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        { FileName = dir, UseShellExecute = true });
    }

    private void BrowseBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose the backup folder",
            FolderName = AppSettings.BackupFolder
        };
        if (dlg.ShowDialog(this) == true)
        {
            AppSettings.BackupFolder = dlg.FolderName;
            TxtBackupFolderBox.Text = dlg.FolderName;
            TxtBackupFolderError.Visibility = Visibility.Collapsed;
            RefreshBackupCard();
            ShowSettingSaved("Backup folder");
        }
    }

    /// <summary>
    /// Issuing never asks for a folder — cards go to Settings "Save cards
    /// to". A missing folder is created on first issue; only when it cannot
    /// be created (or written to) is the issue blocked BEFORE anything is
    /// written, with the reason in the status bar and an Open Settings link.
    /// </summary>
    /// <summary>Test seam for the X16 blocked-folder dialog: invoked with
    /// (owner, folder, reason); return true = "Open Settings" chosen.</summary>
    internal static Func<Window, string, string?, bool>? IssueOutputBlockedOverride;

    internal bool EnsureIssueOutputFolder(Window owner)
    {
        var dir = AppSettings.SaveFolder;
        if (IsWritableDir(dir)) return true;
        string? reason = null;
        try
        {
            Directory.CreateDirectory(dir);
            if (IsWritableDir(dir)) return true;
            reason = "the folder is not writable";
        }
        catch (Exception ex) { reason = ex.Message; }
        // X16/§4.4: blocked dialog — Cancel, or Open Settings (default).
        // Test seam: override returns true when the operator picked
        // "Open Settings" (navigates there), false on Cancel.
        if (IssueOutputBlockedOverride?.Invoke(owner, dir, reason) is { } ov)
        {
            if (ov) ShowArea("settings");
            return false;   // issue stays blocked either way
        }
        var dlg = new IDForge.Dialogs.AppDialog
        {
            // Owner requires a previously-shown window (tests pass unshown ones).
            Owner = owner.IsLoaded ? owner : null,
            Title = "Card folder",
            Heading = $"Cards can't be saved to {dir}",
            Sentence = reason
        };
        dlg.SetBodyText("Choose a different folder in Settings, or cancel.");
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        dlg.AddButton(Messages.OutputFolderMissingConfirm, isDefault: true, onClick: () =>
        {
            dlg.CloseWith(true);
            ShowArea("settings");
        });
        dlg.ShowDialog();
        return false;
    }

    private static bool IsWritableDir(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            var probe = Path.Combine(dir, $".idforge-write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, [0]);
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    // ---------------- save / issue ----------------

    /// <summary>Default save folder: Documents\IDForge Cards (created on demand).</summary>
    internal static string DefaultCardDir()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dir = Path.Combine(docs, "IDForge Cards");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Prompts for the card image destination; null = user cancelled.
    /// pdf=true switches the dialog to PDF (Save card as…, D11).</summary>
    private string? PickCardImagePath(string defaultName, bool pdf = false)
    {
        var dlg = new SaveFileDialog
        {
            Title = pdf ? "Save card as PDF" : "Save card image",
            Filter = pdf ? "PDF document (*.pdf)|*.pdf" : "PNG image (*.png)|*.png",
            FileName = defaultName,
            InitialDirectory = DefaultCardDir()
        };
        return dlg.ShowDialog(DialogOwner) == true ? dlg.FileName : null;
    }

    /// <summary>
    /// Loads an employee into the New card form. When the latest issue has a
    /// stored photo (J-D), the cutout, transform, nudges and bg mode are
    /// restored so the operator can adjust settings and issue a new version.
    /// </summary>
    private void LoadEmployeeIntoNewCard(Employee emp, DateOnly? printDate = null)
    {
        ShowArea("newcard");
        _editingEmployee = emp;
        TxtName.Text = emp.Name;
        TxtUid.Text = emp.Uid;
        CmbBlood.SelectedItem = emp.BloodGroup;
        ApplyPositionOptions(emp.Position);
        ApplyContractOptions(emp.ContractType);

        var issue = _svc.Store.LatestIssue(emp.Id);
        // D9/D13: re-issue prefills print date = today; edit-photo-and-card
        // keeps the last issue's print date (a correction, not a renewal).
        DpPrintDate.SelectedDate = (printDate ?? issue?.PrintDate
            ?? Validity.TodayInDhaka()).ToDateTime(TimeOnly.MinValue);
        var settings = IDForge.Core.Issuing.StoredPhotos.ReadSettings(issue?.PhotoSettingsJson);
        var cutout = issue?.PhotoCutoutPath != null
            ? IDForge.Core.Issuing.StoredPhotos.LoadCutout(_svc.PhotoCacheDir, issue.PhotoCutoutPath)
            : null;
        if (cutout != null && settings != null)
        {
            var t = settings.Transform;
            _photoPath = issue!.PhotoOriginalPath != null
                ? IDForge.Core.Issuing.StoredPhotos.Resolve(_svc.PhotoCacheDir, issue.PhotoOriginalPath)
                : null;
            _photoAddedAt = issue!.IssuedAt.LocalDateTime;
            lock (_photoLock)
            {
                _cutout?.Dispose(); _windowImage?.Dispose();
                _cutout = cutout;
                _windowImage = PhotoPipeline.ComposeWindow(cutout, t);
                _autoTransform = new WindowTransform(
                    (float)settings.AutoScale, (float)settings.AutoOffsetX, (float)settings.AutoOffsetY);
            }
            _nudgeZoom = (float)settings.Zoom;
            _nudgeX = (float)settings.OffsetX; _nudgeY = (float)settings.OffsetY;
            PosPanel.SetState(_nudgeZoom, _nudgeX, _nudgeY);
            PosPanel.IsEnabled = true;
            SetBgModeFromTag(settings.BgMode);
            TxtPhotoName.Text = "Stored photo";
            TxtPhotoMeta.Text = $"from issued v{issue!.Version}";
            UpdatePhotoThumb();
            UpdateApproveButton();
            SchedulePreview();
            SetStatus($"Record loaded with stored photo (v{issue.Version}). Adjust and Issue card to save a new version.");
        }
        else
        {
            SetStatus("Record loaded. No stored photo — choose a photo, then Issue card to save a new version.");
        }
        RefreshRecords();
        UpdateUidStatus();
    }

    // ---------------- New card popup (parity §5.3) ----------------

    /// <summary>
    /// Opens the New card form in a popup window prefilled with the record.
    /// reissue=true sets the print date to today (D9); false keeps the last
    /// issue's print date for photo/position corrections (D13).
    /// </summary>
    private void OpenNewCardPopup(Employee emp, bool reissue)
    {
        if (_popupWindow != null) { _popupWindow.Activate(); return; }
        _areaBeforePopup = _area;
        SaveDraftNow();   // persist the page's in-progress draft before prefill
        var popup = new NewCardPopupWindow
        {
            // Owner requires a previously-shown window (tests create unshown
            // windows); in the running app this is always set.
            Owner = IsLoaded ? this : null,
            Title = reissue ? $"Re-issue {emp.Name}'s card" : $"Edit photo and card — {emp.Name}"
        };
        _popupWindow = popup;
        _popupIssuedUid = null;
        popup.PreviewKeyDown -= PopupKeyDown;
        popup.PreviewKeyDown += PopupKeyDown;
        popup.Closed += PopupClosed;
        // ContentControl.Content cannot adopt a visual that still has a
        // visual parent — detach PageNewCard from PagesHost first.
        PagesHost.Children.Remove(PageNewCard);
        _popupEmployee = emp;
        _popupMode = reissue ? "reissue" : "edit";
        _popupDirty = false;
        popup.Content = BuildPopupChrome(popup, emp, reissue);
        LoadEmployeeIntoNewCard(emp,
            printDate: reissue ? Validity.TodayInDhaka() : (DateOnly?)null);
        _popupDirty = false;   // prefill fires change events — not user edits
        if (PopupShowOverride?.Invoke(popup) != true)
            popup.ShowDialog();
    }

    private void PopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_popupWindow != null) PopupCancel(_popupWindow);
            else _popupWindow?.Close();
            e.Handled = true; return;
        }
        // Enter issues — but only from a text field/radio, never from a Button
        // (which would double-fire its own Click) or an open dropdown.
        var fe = Keyboard.FocusedElement;
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
            fe is TextBoxBase or RadioButton or null)
        {
            Save_Click(this, null!);
            e.Handled = true;
            return;
        }
        if (TryHandleAppKey(e.Key)) e.Handled = true;   // F1 help
    }

    /// <summary>Returns PageNewCard to the page host and restores the draft
    /// the operator had before the popup opened.</summary>
    /// <summary>
    /// §2 popup chrome: accent banner + bottom action bar. "edit" mode gets
    /// Save changes / Re-issue / Cancel; "reissue" mode gets
    /// Update record / Re-issue card / Cancel. The form itself stays the
    /// same PageNewCard layout.
    /// </summary>
    private FrameworkElement BuildPopupChrome(Window popup, Employee emp, bool reissue)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var chrome = new ContentControl
        {
            Style = (Style)FindResource("ChromeTitleBar")
        };
        root.Children.Add(chrome);

        var banner = new Border
        {
            Background = (Brush)FindResource("AccentBrush"),
            Padding = new Thickness(16, 10, 16, 10)
        };
        banner.Child = new TextBlock
        {
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("AccentTextBrush"),
            Text = reissue
                ? "The printed card doesn't match this record. Re-issue to print a corrected card."
                : "Details updated — the printed card shows old details until re-issued."
        };
        Grid.SetRow(banner, 1);
        root.Children.Add(banner);

        Grid.SetRow(PageNewCard, 2);
        root.Children.Add(PageNewCard);

        var bar = new Border
        {
            Background = (Brush)FindResource("PanelLightBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10, 16, 10)
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right };
        if (reissue)
        {
            buttons.Children.Add(MakePopupButton("Update record",
                onClick: () => PopupUpdateRecord(popup)));
            buttons.Children.Add(MakePopupButton("Re-issue card", primary: true,
                onClick: () => Save_Click(this, null!)));
        }
        else
        {
            buttons.Children.Add(MakePopupButton("Re-issue",
                onClick: () =>
                {
                    // Switch to re-issue mode: reload with today's print date.
                    var issue = _svc?.Store.LatestIssue(emp.Id);
                    if (issue != null) PopupReissue(popup, emp, issue);
                }));
            buttons.Children.Add(MakePopupButton("Save changes", primary: true,
                onClick: () => PopupUpdateRecord(popup)));
        }
        buttons.Children.Add(MakePopupButton("Cancel", onClick: () => PopupCancel(popup)));
        bar.Child = buttons;
        Grid.SetRow(bar, 3);
        root.Children.Add(bar);

        // 1px window edge overlay — the DWM shadow alone doesn't define the
        // popup boundary against the light main window (Chrome.xaml note).
        // Rectangle, not Border — an empty Border doesn't render its stroke.
        var edge = new System.Windows.Shapes.Rectangle
        {
            Stroke = (Brush)FindResource("ChromeEdgeBrush"),
            StrokeThickness = 1.5,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            RadiusX = 7,
            RadiusY = 7
        };
        Grid.SetRow(edge, 0);
        Grid.SetRowSpan(edge, 4);
        root.Children.Add(edge);
        return root;
    }

    private Button MakePopupButton(string text, bool primary = false,
        Action? onClick = null)
    {
        var b = new Button
        {
            Content = text, Height = 34, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(14, 0, 14, 0),
            Style = (Style)FindResource(primary ? "PrimaryButton" : "SecondaryButton")
        };
        if (onClick != null) b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>§2.2/2.3: details only — no re-issue. Saves via EditRecord.</summary>
    private void PopupUpdateRecord(Window popup)
    {
        var emp = _popupEmployee;
        if (emp == null || _svc == null) { popup.Close(); return; }
        try
        {
            var (name, blood, position, uid, contract, printDate) = GetForm();
            _svc.EditRecord(emp, name, blood, position, contract, printDate,
                uidChanged: false);
            popup.Close();   // PopupClosed refreshes the records list
        }
        catch (Exception ex)
        {
            IDForge.Dialogs.AppDialog.Error(this, "Update record",
                "Couldn't save the record", ex.Message);
        }
    }

    /// <summary>Edit mode → re-issue mode: reload the form as a re-issue.</summary>
    private void PopupReissue(Window popup, Employee emp, CardIssue issue)
    {
        _popupMode = "reissue";
        LoadEmployeeIntoNewCard(emp, printDate: Validity.TodayInDhaka());
        _popupDirty = false;
        // Rebuild chrome with reissue buttons — detach the page from the old
        // chrome Grid first or the re-add throws.
        if (PageNewCard.Parent is Panel oldChrome)
            oldChrome.Children.Remove(PageNewCard);
        popup.Content = BuildPopupChrome(popup, emp, reissue: true);
    }

    /// <summary>Cancel with unsaved changes prompts "Discard changes?" (§2.3).</summary>
    private void PopupCancel(Window popup)
    {
        if (_popupDirty && _popupMode != null &&
            !IDForge.Dialogs.AppDialog.Confirm(this, "Discard changes",
                "Discard changes?",
                "The details you changed won't be saved. The printed card is not affected.",
                "Discard", destructive: true, cancelText: "Keep editing"))
            return;
        popup.Close();
    }

    private void PopupClosed(object? sender, EventArgs e)
    {
        var popup = _popupWindow;
        _popupWindow = null;
        _popupEmployee = null;
        _popupMode = null;
        _popupDirty = false;
        if (popup == null) return;
        popup.PreviewKeyDown -= PopupKeyDown;
        popup.Closed -= PopupClosed;
        popup.Content = null;
        // §2 chrome: PageNewCard may still be parented to the chrome Grid —
        // detach it before reinserting under PagesHost.
        if (PageNewCard.Parent is Panel chrome && !ReferenceEquals(chrome, PagesHost))
            chrome.Children.Remove(PageNewCard);
        if (PageNewCard.Parent != PagesHost)
            PagesHost.Children.Insert(0, PageNewCard);
        PageNewCard.Visibility = Visibility.Collapsed;
        var issuedUid = _popupIssuedUid;
        _popupIssuedUid = null;
        var target = _areaBeforePopup;
        ShowArea(target);
        RestoreDraft();
        if (issuedUid != null && target == "records")
        {
            var row = LstRecords.Items.OfType<RecordRow>()
                .FirstOrDefault(r => r.Emp.Uid == issuedUid);
            if (row != null)
            {
                LstRecords.SelectedItem = row;
                LstRecords.ScrollIntoView(row);
            }
        }
        UpdateStatusBar();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_cutout == null) { SetStatus("Add a photo first."); return; }
        if (_uidDuplicate != null) { SetStatus("Employee ID already exists — open the record to re-issue."); return; }
        if (!FormValid(out var err)) { SetStatus(err); return; }
        var f = GetForm();

        var existing = _svc.Store.FindEmployeeByUid(f.uid);
        if (existing != null)
        {
            // Phase 7: three-way choice — Open record / issue as re-issue / cancel.
            // Cancel is the default: Enter must not silently re-issue.
            var choice = "";
            var dlg = new IDForge.Dialogs.AppDialog
            {
                Owner = DialogOwner, Title = "Duplicate Employee ID",
                Heading = Messages.DuplicateUidHeading
            };
            dlg.SetBodyText(Messages.DuplicateUidBody(f.uid, existing.Name) +
                "\n\nOpen the existing record, or continue to issue a new version?");
            dlg.AddButton(Messages.CancelLabel, isCancel: true, isDefault: true);
            dlg.AddButton("Open record", () => { choice = "open"; dlg.CloseWith(); });
            dlg.AddButton("Issue anyway", () => { choice = "issue"; dlg.CloseWith(); });
            dlg.ShowDialog();
            if (choice == "open") { LoadEmployeeIntoNewCard(existing); return; }
            if (choice != "issue") return;
            // "Issue anyway" -> continue as re-issue on same employee below
        }

        var validUntil = Validity.CalculateValidUntil(f.printDate, f.contract);
        var isReissue = existing != null;
        if (!EnsureIssueOutputFolder(DialogOwner)) return;
        if (!IssueDialogs.ConfirmIssue(DialogOwner, f.name, f.uid, validUntil, isReissue)) return;

        SKBitmap? cutout;
        WindowTransform? transform;
        IDForge.Core.Issuing.IssuePhotoInfo? photoInfo = null;
        lock (_photoLock)
        {
            cutout = _cutout;
            transform = _cutout != null && _autoTransform != null
                ? new WindowTransform(
                    _autoTransform.Scale * _nudgeZoom,
                    _autoTransform.OffsetX + _nudgeX,
                    _autoTransform.OffsetY + _nudgeY)
                : null;
            if (cutout != null)
                photoInfo = new IDForge.Core.Issuing.IssuePhotoInfo(
                    _photoPath, CurrentBgModeTag,
                    _nudgeZoom, _nudgeX, _nudgeY,
                    _autoTransform.Scale, _autoTransform.OffsetX, _autoTransform.OffsetY);
        }
        var issueKey = $"single:{f.uid}:{DateTime.UtcNow.Ticks}";
        var req = new IDForge.Core.Issuing.IssueRequest(
            f.uid, f.name, f.blood, f.position, f.contract, f.printDate,
            cutout, transform, issueKey, RequireNewUid: false,
            IncludePdf: AppSettings.IncludePdf, PhotoInfo: photoInfo);

        BtnSave.IsEnabled = false;
        SetStatus("Issuing...");
        try
        {
            var outcome = await Task.Run(() =>
            {
                using var store = new CardStore(_svc.DbPath);
                return new IDForge.Core.Issuing.CardIssuer(store, AppSettings.SaveFolder).Issue(req);
            });
            if (_closed) return;
            if (!outcome.Success)
            {
                SetStatus($"Issue failed ({outcome.Step}): {outcome.Error}");
                IssueDialogs.ShowIssueFailed(DialogOwner, outcome.Step ?? "issue", outcome.Error ?? "unknown");
                return;
            }
            var issue = outcome.Issue!;
            // D18: every issue/re-issue lands in the record's history timeline.
            var issuedEmp = _svc.Store.FindEmployeeByUid(f.uid);
            if (issuedEmp != null)
                _svc.Store.LogAudit(issuedEmp.Id, isReissue ? "reissue" : "issue",
                    $"Issued v{issue.Version}, valid until {issue.ValidUntil:dd/MM/yyyy}");
            if (_popupWindow != null)
            {
                // Issued from the Re-issue / Edit-photo popup: close it and
                // land back on Records with the row selected.
                _editBannerEmployeeId = 0;
                _popupIssuedUid = f.uid;
                _popupWindow.Close();
                return;
            }
            var savedFiles = outcome.PdfPath != null
                ? $"{outcome.PngPath}\n{outcome.PdfPath}" : outcome.PngPath;
            SetStatus($"Issued v{issue.Version} — valid until {issue.ValidUntil:MMMM yyyy}.\nSaved: {savedFiles}");
            // Phase 7: spec success is a banner, not a dialog.
            ShowSuccessBanner(Messages.IssuedBanner(f.name));

            // reset form (same fields as before: name, UID, photo)
            TxtName.Clear(); TxtUid.Clear();
            _editingEmployee = null;
            _photoPath = null; _photoAddedAt = null;
            TxtPhotoName.Text = "No photo chosen"; TxtPhotoMeta.Text = "";
            ImgPhotoThumb.Source = null;
            lock (_photoLock)
            {
                _cutout?.Dispose(); _windowImage?.Dispose();
                _cutout = _windowImage = null;
            }
            UpdateApproveButton();
            PosPanel.IsEnabled = false;
            PosPanel.SetState(1, 0, 0);
            _nudgeZoom = 1f; _nudgeX = _nudgeY = 0;
            _draftPending = false;
            _draftTimer.Stop();
            NewCardDraft.Clear();
            SetDraftNote("");
            UpdateTitle();
            UpdateUidStatus();
            UpdateFooterChips();
            SchedulePreview();
            RefreshRecords();
        }
        catch (Exception ex)
        {
            SetStatus($"Save failed: {ex.Message}");
        }
        finally { UpdateApproveButton(); }
    }

    // ---------------- records ----------------

    internal sealed record RecordRow(Employee Emp, CardIssue? Issue)
    {
        public string Uid => Emp.Uid;
        public string Name => Emp.Name;
        public string Position => Emp.Position;
        public string ContractType => Emp.ContractType;
        public string ValidUntil => Issue?.ValidUntil.ToString("dd/MM/yyyy") ?? "-";
        public string IssuedOn => Issue?.IssuedAt.LocalDateTime.ToString("dd/MM/yyyy") ?? "-";
        public string LastIssued => Issue?.IssuedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm") ?? "-";
        /// <summary>Sort key for the sortable "Issued on" column.</summary>
        public DateTime IssuedDate => Issue?.IssuedAt.LocalDateTime ?? DateTime.MinValue;
        /// <summary>Current search term — drives match highlighting (§4.3).</summary>
        public string? SearchTerm { get; init; }
        public string Initials => string.Concat(
            Emp.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
               .Take(2).Select(w => char.ToUpperInvariant(w[0])));

        // ---- validity pill (D15) ----
        /// <summary>"Active" / "Expires soon" / "Expired" / "None" — filter key.</summary>
        public string ValidityKind { get; init; } = "None";
        /// <summary>Pill label: "Expires in N days" for the amber state (D15).</summary>
        public string PillText => ValidityKind switch
        {
            "Expires soon" => $"Expires in {ExpiresInDays} day{(ExpiresInDays == 1 ? "" : "s")}",
            "None" => "-",
            _ => ValidityKind
        };
        public int ExpiresInDays => Issue == null ? 0
            : Math.Max(1, Issue.ValidUntil.DayNumber - Validity.TodayInDhaka().DayNumber);
        /// <summary>Template trigger key — same values as ValidityKind.</summary>
        public string PillKind => ValidityKind;
        /// <summary>Fallback glyph for the pill icon (triggers override per kind).</summary>
        public string PillGlyph => "";
    }

    /// <summary>Active / Expires soon (≤30 days) / Expired / None.</summary>
    internal static string ValidityKindFor(DateOnly? validUntil, DateOnly today)
    {
        if (validUntil == null) return "None";
        if (validUntil < today) return "Expired";
        if (validUntil <= today.AddDays(30)) return "Expires soon";
        return "Active";
    }

    private long _undoEmployeeId;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    // J-E: stale-card-image banner shown after editing an issued record.
    private long _editBannerEmployeeId;
    private DateTime _editBannerImageDate;

    /// <summary>
    /// Called after an edit is saved: shows "Card image is from [date].
    /// Re-issue to update the card." for that record until re-issued.
    /// </summary>
    internal void NotifyRecordEdited(Employee emp, DateTimeOffset imageIssuedAt)
    {
        _editBannerEmployeeId = emp.Id;
        _editBannerImageDate = imageIssuedAt.LocalDateTime;
        TxtEditBanner.Text =
            $"Card image is from {_editBannerImageDate:dd/MM/yyyy}. Re-issue to update the card.";
        RefreshRecords();
        var row = LstRecords.Items.OfType<RecordRow>()
            .FirstOrDefault(r => r.Emp.Id == emp.Id);
        if (row != null) LstRecords.SelectedItem = row;
        else PnlEditBanner.Visibility = Visibility.Collapsed;
    }

    private void ReissueBanner_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee != null) Reissue_Click(this, e);
    }

    // Issued-date "Custom…" range (parity §4.2).
    private DateOnly? _issuedFrom, _issuedTo;
    private int _issuedFilterPrevIndex;

    private void RecordFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_svc == null) return;   // combo init fires before the ctor finishes
        if (ReferenceEquals(sender, CmbIssuedFilter) &&
            CmbIssuedFilter.SelectedItem is ComboBoxItem ci &&
            ci.Content?.ToString() == "Custom…")
        {
            var prev = _issuedFilterPrevIndex;
            var range = PickIssuedRange(_issuedFrom, _issuedTo);
            if (range == null)
            {
                // cancelled — revert to the previous choice
                CmbIssuedFilter.SelectedIndex = prev;
                return;   // reverting fires this handler again with a real option
            }
            (_issuedFrom, _issuedTo) = range.Value;
        }
        else if (ReferenceEquals(sender, CmbIssuedFilter))
        {
            _issuedFilterPrevIndex = CmbIssuedFilter.SelectedIndex;
            if (CmbIssuedFilter.SelectedItem is ComboBoxItem ci2 &&
                ci2.Content?.ToString() != "Custom…")
            {
                _issuedFrom = _issuedTo = null;
            }
        }
        ApplyRecordFilters();
    }

    /// <summary>Small from/to date dialog for the Issued date "Custom…" filter.
    /// Returns null when cancelled.</summary>
    private (DateOnly From, DateOnly To)? PickIssuedRange(DateOnly? from, DateOnly? to)
    {
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = this, Title = "Issued date", Heading = "Custom issued date range",
            Width = 380
        };
        dlg.SetBodyText("Show records issued between these dates (leave empty for no limit).", wrap: true);
        var dpFrom = new DatePicker
        {
            SelectedDate = (from ?? Validity.TodayInDhaka().AddMonths(-3)).ToDateTime(TimeOnly.MinValue),
            Width = 160
        };
        var dpTo = new DatePicker
        {
            SelectedDate = (to ?? Validity.TodayInDhaka()).ToDateTime(TimeOnly.MinValue),
            Width = 160
        };
        var form = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        form.Children.Add(new TextBlock { Text = "From" });
        form.Children.Add(dpFrom);
        form.Children.Add(new TextBlock { Text = "To", Margin = new Thickness(0, 8, 0, 0) });
        form.Children.Add(dpTo);
        dlg.SetBody(form);
        (DateOnly, DateOnly)? result = null;
        var ok = dlg.AddButton("Apply", isDefault: true);
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        ok.Click += (_, _) =>
        {
            result = (dpFrom.SelectedDate is DateTime f ? DateOnly.FromDateTime(f) : DateOnly.MinValue,
                      dpTo.SelectedDate is DateTime t ? DateOnly.FromDateTime(t) : DateOnly.MaxValue);
            dlg.CloseWith(true);
        };
        dlg.ShowDialog();
        return result;
    }

    private void ApplyRecordFilters()
    {
        // 30-day retention purge runs once at startup (ctor), never on refresh (J-E).
        var term = TxtSearch.Text.Trim();
        var contract = CmbContractFilter.SelectedItem as ComboBoxItem;
        var validity = CmbValidityFilter.SelectedItem as ComboBoxItem;
        var issued = CmbIssuedFilter.SelectedItem as ComboBoxItem;
        var contractTag = contract?.Tag as string;   // null = "Contract: Any"
        var validityF = validity?.Content?.ToString() ?? "Any validity";
        var issuedF = issued?.Content?.ToString() ?? "Any date";
        var customIssued = issuedF == "Custom…";
        var today = Validity.TodayInDhaka();
        var rows = new List<RecordRow>();
        var issuedCount = 0;
        foreach (var emp in _svc.Store.AllEmployees())
        {
            var issue = _svc.Store.LatestIssue(emp.Id);
            if (issue != null) issuedCount++;
            if (term.Length > 0 &&
                emp.Uid.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0 &&
                emp.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (!string.IsNullOrEmpty(contractTag)
                && !string.Equals(emp.ContractType, contractTag, StringComparison.OrdinalIgnoreCase))
                continue;
            var kind = ValidityKindFor(issue?.ValidUntil, today);
            if (validityF is "Active" or "Expires soon" or "Expired" && kind != validityF)
                continue;
            if (!customIssued && issuedF is "Last 30 days" or "Last 12 months")
            {
                if (issue == null) continue;
                var days = issuedF == "Last 30 days" ? 30 : 365;
                if (issue.IssuedAt.LocalDateTime.Date < today.ToDateTime(TimeOnly.MinValue).Date.AddDays(-days))
                    continue;
            }
            else if (customIssued)
            {
                if (issue == null) continue;
                var d = DateOnly.FromDateTime(issue.IssuedAt.LocalDateTime.Date);
                if ((_issuedFrom != null && d < _issuedFrom) ||
                    (_issuedTo != null && d > _issuedTo))
                    continue;
            }
            rows.Add(new RecordRow(emp, issue)
            {
                ValidityKind = kind,
                SearchTerm = term.Length > 0 ? term : null
            });
        }
        // Default order: most recently issued first; the "Issued on" header
        // re-sorts through the DataGrid's own sort descriptions.
        rows.Sort((a, b) => b.IssuedDate.CompareTo(a.IssuedDate));
        LstRecords.ItemsSource = rows;
        TxtRecordCount.Text = $"{rows.Count} match{(rows.Count == 1 ? "" : "es")}";
        TxtRecordsSubtitle.Text =
            $"{issuedCount} issued card{(issuedCount == 1 ? "" : "s")}. " +
            "Find a card to reprint, re-issue, correct or remove it.";
        UpdateStatusBar();   // D4: "N cards on record · N expire this month"
        // Keep the detail pane populated: auto-select the first match when
        // nothing is selected (e.g. on first load or after a filter change
        // dropped the previous selection).
        if (LstRecords.SelectedItem == null && rows.Count > 0)
            LstRecords.SelectedItem = rows[0];
        if (LstRecords.SelectedItem == null) UpdateRecordButtons(null);
    }

    private void RefreshRecords() => ApplyRecordFilters();

    private void Search_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) ApplyRecordFilters();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        BtnClearSearch.Visibility = string.IsNullOrEmpty(TxtSearch.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        ApplyRecordFilters();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        TxtSearch.Clear();
        ApplyRecordFilters();
    }

    private void PageRecords_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateRecordsBodyHeight();

    private void UpdateRecordsBodyHeight()
    {
        // The detail pane's action row is pinned to the bottom of the visible
        // page: give the body at least the ScrollViewer's viewport height so
        // the * row absorbs the slack instead of the pane collapsing, and cap
        // the grid+pane row at the remaining viewport height so a large record
        // set scrolls inside the DataGrid instead of stretching the page.
        if (PnlRecordsBody == null || PageRecords == null) return;
        var vh = PageRecords.ViewportHeight;
        PnlRecordsBody.MinHeight = vh;
        var headers = PnlRecordsBody.RowDefinitions.Count > 1
            ? PnlRecordsBody.RowDefinitions[0].ActualHeight
            + PnlRecordsBody.RowDefinitions[1].ActualHeight
            : 0;
        if (GridRecordsBody != null)
            GridRecordsBody.MaxHeight = Math.Max(200, vh - headers - 8);
    }

    private void Record_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (LstRecords.SelectedItem is not RecordRow row) { UpdateRecordButtons(null); return; }
        _selectedEmployee = row.Emp;
        _selectedIssue = row.Issue;
        UpdateRecordButtons(row);
        TxtRecordInfo.Text = $"{row.Emp.Name} — {row.Emp.Position}, {row.Emp.ContractType}";
        ShowRecordDetails(row);
    }

    private void UpdateRecordButtons(RecordRow? row)
    {
        BtnReprint.IsEnabled = row?.Issue != null;
        BtnReissue.IsEnabled = row != null;
        BtnExportRec.IsEnabled = row?.Issue != null;
        BtnEditRec.IsEnabled = row != null;
        BtnEditPhotoCard.IsEnabled = row != null;
        BtnDeleteRec.IsEnabled = row != null;
        var hasFile = row?.Issue?.OutputPngPath != null && File.Exists(row.Issue.OutputPngPath);
        BtnShowFile.IsEnabled = hasFile;
        BtnOpenPreview.IsEnabled = hasFile;
        if (row == null)
        {
            ImgRecPreview.Source = null;
            TxtRecPreviewEmpty.Visibility = Visibility.Visible;
            TxtRecordInfo.Text = "";
            TxtRecPosition.Text = "";
            PnlRecPill.Visibility = Visibility.Collapsed;
            DtlDetails.Children.Clear();
            LstHistory.ItemsSource = null;
            TxtHistoryEmpty.Visibility = Visibility.Visible;
            PnlEditBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowRecordDetails(RecordRow row)
    {
        var emp = row.Emp;
        var issue = row.Issue;
        PnlEditBanner.Visibility = _editBannerEmployeeId == emp.Id
            ? Visibility.Visible : Visibility.Collapsed;
        // Header: name, position · contract, validity pill (D15).
        TxtRecordInfo.Text = emp.Name;
        TxtRecPosition.Text = $"{emp.Position} · {emp.ContractType}";
        UpdateRecPill(row.ValidityKind, row.PillText);
        // Card thumbnail: the saved PNG — our own card render (D20).
        if (issue?.OutputPngPath != null && File.Exists(issue.OutputPngPath))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(issue.OutputPngPath);
                bmp.EndInit();
                ImgRecPreview.Source = bmp;
                TxtRecPreviewEmpty.Visibility = Visibility.Collapsed;
            }
            catch { ImgRecPreview.Source = null; TxtRecPreviewEmpty.Visibility = Visibility.Visible; }
        }
        else { ImgRecPreview.Source = null; TxtRecPreviewEmpty.Visibility = Visibility.Visible; }

        void AddPair(string label, string value)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
            sp.Children.Add(new TextBlock { Text = label, Width = 110,
                Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12 });
            sp.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(value) ? "-" : value,
                FontSize = 12, TextWrapping = TextWrapping.Wrap });
            DtlDetails.Children.Add(sp);
        }
        DtlDetails.Children.Clear();
        AddPair("Employee ID", emp.Uid);
        AddPair("Blood group", emp.BloodGroup);
        AddPair("Contract", emp.ContractType);
        AddPair("Issued on", row.IssuedOn);
        AddPair("Valid until", row.ValidUntil);
        AddPair("Files", issue?.OutputPdfPath != null ? "Image + PDF" : "Image");

        // History timeline (D18): every audit event, newest first, dot colour
        // by event kind — issue/re-issue primary, reprint success, edit warning,
        // delete/restore/purge muted.
        try
        {
            var items = _svc.Store.AuditForEmployee(emp.Id).Select(ToHistoryItem).ToList();
            LstHistory.ItemsSource = items;
            TxtHistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { LstHistory.ItemsSource = null; TxtHistoryEmpty.Visibility = Visibility.Visible; }
    }

    internal sealed record HistoryItem(Brush Dot, string Action, string When, string Detail)
    {
        /// <summary>Muted second line: "dd/MM/yyyy HH:mm · detail".</summary>
        public string SubLine => string.IsNullOrEmpty(Detail) ? When : $"{When} · {Detail}";
    }

    private HistoryItem ToHistoryItem(AuditEntry a)
    {
        var (label, dot) = a.Action.ToLowerInvariant() switch
        {
            "issue" => ("First issued", "PrimaryBrush"),
            "reissue" => ("Re-issued", "PrimaryBrush"),
            "reprint" => ("Reprinted", "SuccessBrush"),
            "edit" => ("Edited", "WarningBrush"),
            "replace" => ("Details replaced", "WarningBrush"),
            "delete" => ("Deleted", "MutedBrush"),
            "restore" => ("Restored", "MutedBrush"),
            "purge" => ("Removed for good", "MutedBrush"),
            "save-as" => ("Saved card as", "MutedBrush"),
            _ => (a.Action, "MutedBrush")
        };
        return new HistoryItem(
            (Brush)FindResource(dot),
            label,
            a.At.LocalDateTime.ToString("dd/MM/yyyy HH:mm"),
            a.Detail ?? "");
    }

    /// <summary>Validity pill in the detail-pane header — same colours as the
    /// grid pill (RecPillTemplate triggers).</summary>
    private void UpdateRecPill(string kind, string text)
    {
        PnlRecPill.Visibility = Visibility.Visible;
        TxtRecPillText.Text = text;
        var (bg, border, fg, glyph) = kind switch
        {
            "Active" => ("#1A16A34A", "#3316A34A", "#16A34A", "\uF111"),
            "Expires soon" => ("#1AD97706", "#33D97706", "#B45309", "\uF254"),
            "Expired" => ("#FFFFFF", "#E5E7EB", "#6B7280", "\uF273"),
            _ => ("Transparent", "Transparent", "#9CA3AF", "")
        };
        PnlRecPill.Background = BrushOf(bg);
        PnlRecPill.BorderBrush = BrushOf(border);
        TxtRecPillText.Foreground = BrushOf(fg);
        TxtRecPillIcon.Text = glyph;
        TxtRecPillIcon.Foreground = BrushOf(fg);
        TxtRecPillIcon.Visibility = glyph.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Brush BrushOf(string hex) => hex switch
    {
        "Transparent" => Brushes.Transparent,
        _ => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!)
    };

    private void ShowCardFile_Click(object sender, RoutedEventArgs e)
    {
        var path = _selectedIssue?.OutputPngPath;
        if (path == null || !File.Exists(path))
        { SetStatus("No card file for this record."); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(DialogOwner, "Show file", "Can't open file", ex.Message); }
    }

    /// <summary>"Open full preview" — our own card render at full size (D20).</summary>
    private void OpenPreview_Click(object sender, RoutedEventArgs e)
    {
        var path = _selectedIssue?.OutputPngPath;
        if (path == null || !File.Exists(path))
        { SetStatus("No card image for this record."); return; }
        try
        {
            new IDForge.Dialogs.CardPreviewWindow(path, _selectedEmployee?.Name ?? "Card")
            { Owner = DialogOwner }.ShowDialog();
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(DialogOwner, "Preview", "Can't open preview", ex.Message); }
    }

    // ---------------- records grid row thumbnails (§4.3, 28×32) ----------------

    // ConcurrentDictionary: RecThumb_Loaded reads on the UI thread while the
    // Task.Run continuation writes on a thread-pool thread — a plain
    // Dictionary corrupts under concurrent read+write (InvalidOperationException).
    private readonly ConcurrentDictionary<long, System.Windows.Media.ImageSource?> _recThumbs = new();

    /// <summary>Loads the stored per-issue photo into the row thumbnail,
    /// composed exactly like the card's photo window. Cached per employee;
    /// the bitmap work runs off the UI thread.</summary>
    private void RecThumb_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image img || img.DataContext is not RecordRow row) return;
        var empId = row.Emp.Id;
        if (_recThumbs.TryGetValue(empId, out var cached)) { img.Source = cached; return; }
        img.Source = null;
        var cutoutRel = row.Issue?.PhotoCutoutPath;
        var settingsJson = row.Issue?.PhotoSettingsJson;
        if (cutoutRel == null) { _recThumbs[empId] = null; return; }
        var cacheDir = _svc.PhotoCacheDir;
        _ = Task.Run(() =>
            {
                try
                {
                    var cut = IDForge.Core.Issuing.StoredPhotos.LoadCutout(cacheDir, cutoutRel);
                    if (cut == null) return (System.Windows.Media.ImageSource?)null;
                    using (cut)
                    {
                        var t = IDForge.Core.Issuing.StoredPhotos.ReadSettings(settingsJson)?.Transform
                            ?? WindowComposer.CenterCover(cut);
                        using var win = PhotoPipeline.ComposeWindow(cut, t);
                        return SKBitmapToThumb(win, 64);
                    }
                }
                catch { return (System.Windows.Media.ImageSource?)null; }
            })
            .ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                var src = t.Result;
                _recThumbs[empId] = src;
                if (Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(() =>
                {
                    // The cell may have been recycled onto another row.
                    if (img.DataContext is RecordRow r2 && r2.Emp.Id == empId)
                        img.Source = src;
                });
            }, TaskScheduler.Default);
    }

    private void UndoDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_undoEmployeeId == 0) return;
        var id = _undoEmployeeId;
        _undoEmployeeId = 0;
        _undoTimer.Stop();
        PnlUndo.Visibility = Visibility.Collapsed;
        try
        {
            var emp = _svc.Store.FindEmployeeById(id);
            _svc.Store.RestoreEmployee(id);
            _svc.Store.LogAudit(id, "restore", $"Undid delete of {emp?.Name} ({emp?.Uid})");
            SetStatus($"Restored {emp?.Name}.");
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(this, "Undo", "Undo failed", ex.Message); }
        ApplyRecordFilters();
        RefreshDataDependentUi();
    }

    /// <summary>D10: rebuilds the stored card exactly — same print date,
    /// validity and stored photo — and writes it to the chosen PNG path.
    /// No new issue version, no validity change; logged for the timeline.</summary>
    private void Reprint_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null || _selectedIssue == null) return;
        var path = PickCardImagePath(
            $"{Core.Uid.FileToken(_selectedEmployee.Uid)}_v{_selectedIssue.Version}.png");
        if (path == null) return;
        try
        {
            var (pdf, png) = _svc.ExportCard(_selectedEmployee, _selectedIssue, pngPath: path);
            _svc.Store.LogAudit(_selectedEmployee.Id, "reprint",
                $"Reprinted v{_selectedIssue.Version} to {Path.GetFileName(png)}");
            RefreshRecordHistoryOnly();
            IDForge.Dialogs.AppDialog.Info(DialogOwner, "Reprint", "Card reprinted",
                $"v{_selectedIssue.Version}:\n{pdf}\n{png}");
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(DialogOwner, "Reprint", "Reprint failed", ex.Message); }
    }

    /// <summary>Re-renders just the history list after an audit write that
    /// doesn't change the record rows themselves.</summary>
    private void RefreshRecordHistoryOnly()
    {
        if (_selectedEmployee == null) return;
        try
        {
            var items = _svc.Store.AuditForEmployee(_selectedEmployee.Id)
                .Select(ToHistoryItem).ToList();
            LstHistory.ItemsSource = items;
            TxtHistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { }
    }

    internal Window BuildAboutDialog()
    {
        // §4.5/X4: version number only — no company name, no support line.
        // Shows the real data folder and the records count.
        var version = AppInfo.Version;
        var records = _svc?.Store.AllEmployees().Count ?? 0;
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = this, Title = "IDForge", Heading = $"IDForge {version}",
            Sentence = $"Created by {AppInfo.CreatorName}",
            Width = 440
        };
        dlg.SetBodyText(
            $"Data folder: {AppPaths.DataDir}\n" +
            $"Records: {records:N0}\n\n" +
            "Works fully offline — no data leaves this PC.");
        dlg.AddButton("Keyboard shortcuts", () => ShowHelp());
        dlg.AddButton("Close", isDefault: true, isCancel: true);
        return dlg;
    }

    /// <summary>
    /// Sizes the window to the primary work area (taskbar excluded) and restores
    /// the saved bounds only when they still land on a connected screen.
    /// </summary>
    private void FitWindowToWorkArea()
    {
        var wa = SystemParameters.WorkArea;
        // Do NOT set MaxWidth/MaxHeight here: WPF honours them even when the
        // window is maximized, so a cap even a few DIPs below the monitor's
        // work area leaves uncovered strips at the right/bottom edge (visible
        // at 125% scaling, where WorkArea DIPs round differently). The
        // Width/Height clamps below still keep the restored size on-screen.
        double maxW = wa.Width * 0.95, maxH = wa.Height * 0.95;
        Width = Math.Max(MinWidth, Math.Min(1080, maxW));
        Height = Math.Max(MinHeight, Math.Min(750, maxH));

        if (AppSettings.WindowBounds is { } bb)
        {
            double w = Math.Min(Math.Max(bb.Width, MinWidth), maxW);
            double h = Math.Min(Math.Max(bb.Height, MinHeight), maxH);
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var inter = Rect.Intersect(new Rect(bb.Left, bb.Top, w, h), vs);
            // Restore only when a usable chunk (>=100x40 px, enough for the title
            // bar) is still on a connected screen; otherwise fall back to center.
            if (!inter.IsEmpty && inter.Width >= 100 && inter.Height >= 40)
            {
                Left = bb.Left; Top = bb.Top; Width = w; Height = h;
                WindowStartupLocation = WindowStartupLocation.Manual;
                return;
            }
        }
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    /// <summary>D9: Re-issue opens the New card popup prefilled with this
    /// card's details and stored photo, print date = today.</summary>
    private void Reissue_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null) return;
        OpenNewCardPopup(_selectedEmployee, reissue: true);
    }

    /// <summary>D13: Edit photo and card… opens the same popup so the photo
    /// and its position can be changed; print date stays at the last issue's.</summary>
    private void EditPhotoCard_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null) return;
        OpenNewCardPopup(_selectedEmployee, reissue: false);
    }

    /// <summary>D11: Save card as… — PNG or PDF chosen each time, PNG default.</summary>
    private void ExportRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null || _selectedIssue == null) return;
        var emp = _selectedEmployee;
        var issue = _selectedIssue;
        var wantPdf = false;
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = DialogOwner, Title = "Save card as", Heading = $"Save {emp.Name}'s card"
        };
        dlg.SetBodyText("Choose the file format.", wrap: true);
        var form = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var rbPng = new RadioButton { Content = "PNG image (.png)", IsChecked = true, Margin = new Thickness(0, 0, 0, 6) };
        var rbPdf = new RadioButton { Content = "PDF document (.pdf)" };
        form.Children.Add(rbPng);
        form.Children.Add(rbPdf);
        dlg.SetBody(form);
        var ok = dlg.AddButton("Save as…", isDefault: true);
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        ok.Click += (_, _) => { wantPdf = rbPdf.IsChecked == true; dlg.CloseWith(true); };
        if (dlg.ShowDialog() != true) return;

        var path = PickCardImagePath(
            $"{Core.Uid.FileToken(emp.Uid)}_v{issue.Version}.{(wantPdf ? "pdf" : "png")}",
            wantPdf);
        if (path == null) return;
        try
        {
            var written = _svc.ExportCardAs(emp, issue, path, wantPdf);
            _svc.Store.LogAudit(emp.Id, "save-as",
                $"Saved v{issue.Version} as {Path.GetFileName(written)}");
            RefreshRecordHistoryOnly();
            IDForge.Dialogs.AppDialog.Info(DialogOwner, "Save card as", "Card saved", written);
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(DialogOwner, "Save card as", "Save failed", ex.Message); }
    }

    // ---------------- records management ----------------

    private void EditRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null) return;
        var emp = _selectedEmployee;
        var issue = _selectedIssue ?? _svc.Store.LatestIssue(emp.Id);
        var dlg = BuildRecordEditDialog(emp, issue);
        if (dlg.ShowDialog() != true) return;
        var p = (RecordEditDialogState)dlg.Tag!;

        // X1/§9.5: details only — the Employee ID is locked in the dialog,
        // so there is no UID-change path here.
        try
        {
            var newIssue = _svc.EditRecord(emp, p.Name.Trim(), p.Blood, p.Position,
                p.Contract, p.PrintDate, uidChanged: false);
            // J-E: the saved card image is unchanged — banner prompts re-issue.
            if (issue != null) NotifyRecordEdited(emp, issue.IssuedAt);
            else RefreshRecords();
            SetStatus(newIssue != null
                ? $"Saved. New card version v{newIssue.Version}, valid until {newIssue.ValidUntil:MMMM yyyy}."
                : "Saved.");
        }
        catch (Exception ex) { IDForge.Dialogs.AppDialog.Error(this, "Edit record", "Save failed", ex.Message); }
    }

    private sealed class RecordEditDialogState
    {
        public string Uid = ""; public string Name = ""; public string Blood = "N/A";
        public string Position = ""; public string Contract = "Permanent"; public DateOnly PrintDate;
    }

    private Window BuildRecordEditDialog(Employee emp, CardIssue? issue)
    {
        var state = new RecordEditDialogState
        {
            Uid = emp.Uid, Name = emp.Name, Blood = emp.BloodGroup,
            Position = emp.Position, Contract = emp.ContractType,
            PrintDate = issue?.PrintDate ?? Validity.TodayInDhaka()
        };
        var txtUid = new TextBox { Text = state.Uid, Width = 200, IsReadOnly = true };
        var txtName = new TextBox { Text = state.Name, Width = 200 };
        var cmbBlood = new ComboBox { Width = 200, ItemsSource = Config.BloodGroups, SelectedItem = state.Blood };
        var cmbPos = new ComboBox
        {
            Width = 200,
            ItemsSource = CardOptions.PositionOptionsFor(state.Position),
            SelectedItem = state.Position,
            ToolTip = CardOptions.IsRetiredPosition(state.Position)
                ? "This position is no longer offered in Settings — kept for this record."
                : null
        };
        var cmbCt = new ComboBox
        {
            Width = 200,
            ItemsSource = CardOptions.ContractOptionsFor(state.Contract),
            SelectedItem = state.Contract,
            ToolTip = CardOptions.IsRetiredContract(state.Contract)
                ? "This contract type is no longer offered in Settings — kept for this record."
                : null
        };
        var dp = new DatePicker { SelectedDate = state.PrintDate.ToDateTime(TimeOnly.MinValue), Width = 200 };
        var validLabel = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Foreground = AccentBrush };

        void RefreshValid()
        {
            var ct = cmbCt.SelectedItem as string ?? "Permanent";
            var pd = dp.SelectedDate is DateTime d ? DateOnly.FromDateTime(d) : state.PrintDate;
            var vu = Validity.CalculateValidUntil(pd, ct);
            validLabel.Text = $"Valid until: {vu:MMMM yyyy}";
        }
        cmbCt.SelectionChanged += (_, _) => RefreshValid();
        dp.SelectedDateChanged += (_, _) => RefreshValid();
        RefreshValid();

        var issuedOn = issue?.IssuedAt.LocalDateTime;
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = this, Title = "Edit record",
            Heading = $"Edit {emp.Name}",
            Width = 400
        };
        var form = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        form.Children.Add(new TextBlock
        {
            Text = $"Employee ID {emp.Uid}" +
                (issuedOn != null ? $" · issued {issuedOn:dd/MM/yyyy}" : ""),
            Style = (Style)dlg.FindResource("DialogBody")
        });
        form.Children.Add(new TextBlock { Text = "Employee ID" });
        form.Children.Add(txtUid);
        form.Children.Add(new TextBlock
        {
            Text = "🔒  Can't be changed after issue",
            FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)dlg.FindResource("MutedBrush")
        });
        form.Children.Add(new TextBlock { Text = "Full name", Margin = new Thickness(0,8,0,0) });
        form.Children.Add(txtName);
        form.Children.Add(new TextBlock { Text = "Blood group", Margin = new Thickness(0,8,0,0) });
        form.Children.Add(cmbBlood);
        form.Children.Add(new TextBlock { Text = "Position", Margin = new Thickness(0,8,0,0) });
        form.Children.Add(cmbPos);
        form.Children.Add(new TextBlock { Text = "Contract type", Margin = new Thickness(0,8,0,0) });
        form.Children.Add(cmbCt);
        form.Children.Add(new TextBlock { Text = "Print date", Margin = new Thickness(0,8,0,0) });
        form.Children.Add(dp);
        form.Children.Add(validLabel);
        form.Children.Add(new Border
        {
            Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(10),
            CornerRadius = new CornerRadius(6),
            Background = (Brush)dlg.FindResource("AccentBrush"),
            Child = new TextBlock
            {
                Text = "The printed card shows the old details. Re-issue to print a corrected card.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)dlg.FindResource("AccentTextBrush")
            }
        });
        dlg.SetBody(form);
        var saveBtn = dlg.AddButton("Save changes", isDefault: true);
        dlg.AddButton(Messages.CancelLabel, isCancel: true);
        saveBtn.Click += (_, _) =>
        {
            state.Uid = txtUid.Text; state.Name = txtName.Text;
            state.Blood = cmbBlood.SelectedItem as string ?? "N/A";
            state.Position = cmbPos.SelectedItem as string ?? "";
            state.Contract = cmbCt.SelectedItem as string ?? "Permanent";
            state.PrintDate = dp.SelectedDate is DateTime d ? DateOnly.FromDateTime(d) : state.PrintDate;
            dlg.CloseWith(true);
        };
        dlg.Tag = state;
        return dlg;
    }

    /// <summary>Injectable confirm for tests; null shows the Yes/No prompt.</summary>
    internal static Func<string, bool>? ConfirmDeleteRecord;

    private void DeleteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedEmployee == null) return;
        var emp = _selectedEmployee;
        var deletedOn = DateTime.Now;
        var purgeOn = deletedOn.AddDays(30);
        var prompt = $"{Messages.DeleteRecordHeading(emp.Name)}\n{Messages.DeleteRecordBody(deletedOn, purgeOn)}";
        var r = ConfirmDeleteRecord?.Invoke(prompt) == true
            ? MessageBoxResult.Yes
            : ConfirmDeleteRecord != null ? MessageBoxResult.No
            : IDForge.Dialogs.AppDialog.Confirm(this, "Delete record",
                Messages.DeleteRecordHeading(emp.Name),
                Messages.DeleteRecordBody(deletedOn, purgeOn),
                "Delete", destructive: true, cancelText: "Keep record",
                confirmStyle: (Style)FindResource("DestructiveOutlineButton"))
              ? MessageBoxResult.Yes : MessageBoxResult.No;
        if (r != MessageBoxResult.Yes) return;
        _svc.Store.SoftDeleteEmployee(emp.Id);
        _svc.Store.LogAudit(emp.Id, "delete", $"Soft-deleted {emp.Name} ({emp.Uid})");
        // Undo banner for 10 seconds.
        _undoEmployeeId = emp.Id;
        TxtUndo.Text = $"Deleted {emp.Name} ({emp.Uid})";
        PnlUndo.Visibility = Visibility.Visible;
        _undoTimer.Stop();
        _undoTimer.Start();
        SetStatus($"Deleted {emp.Name}. Restore via Records → Deleted records, or Undo.");
        _selectedEmployee = null;
        _selectedIssue = null;
        UpdateRecordButtons(null);
        ApplyRecordFilters();
        RefreshDataDependentUi();
    }

    /// <summary>D14/§5.2: Deleted records window — restore or remove for good,
    /// 30-day retention note, automatic purge still runs at startup only.</summary>
    private void DeletedRecords_Click(object sender, RoutedEventArgs e)
    {
        if (_svc.Store.DeletedEmployees().Count == 0)
        {
            IDForge.Dialogs.AppDialog.Info(DialogOwner, "Deleted records",
                Messages.DeletedRecordsHeading, "No deleted records.");
            return;
        }
        var win = new IDForge.Dialogs.DeletedRecordsWindow(_svc) { Owner = DialogOwner };
        win.Closed += (_, _) => { ApplyRecordFilters(); RefreshDataDependentUi(); };
        win.ShowDialog();
    }

    // ---------------- Data tools menu (§4.1/D5) ----------------

    private void DataTools_Click(object sender, RoutedEventArgs e)
    {
        PopupDataTools.IsOpen = !PopupDataTools.IsOpen;
        TxtDataToolsChevron.Text = PopupDataTools.IsOpen ? "\uF077" : "\uF078";  // up / down
        UpdateDataToolsButtonState();
    }

    private void DataTools_Closed(object sender, EventArgs e)
    {
        TxtDataToolsChevron.Text = "\uF078";
        UpdateDataToolsButtonState();
    }

    /// <summary>Secondary/bordered look; accent tint while its menu is open.</summary>
    private void UpdateDataToolsButtonState()
    {
        var open = PopupDataTools.IsOpen;
        BtnDataTools.Background = open
            ? (Brush)FindResource("PrimaryTintBrush")
            : (Brush)FindResource("WhiteBrush");
        BtnDataTools.BorderBrush = open
            ? (Brush)FindResource("PrimaryBrush")
            : (Brush)FindResource("BorderBrush");
    }

    /// <summary>Menu items close the popup after acting — wired once in the ctor.</summary>
    private void WireDataToolsPopup()
    {
        PopupDataTools.AddHandler(Button.ClickEvent,
            new RoutedEventHandler((_, _) => PopupDataTools.IsOpen = false), handledEventsToo: true);
    }

    private void BackupNowMenu_Click(object sender, RoutedEventArgs e) => BackupNowSafe();

    private void ExportCsv_Click(object sender, RoutedEventArgs e) => ExportRecords(false);
    private void ExportJson_Click(object sender, RoutedEventArgs e) => ExportRecords(true);

    private void ExportRecords(bool json)
    {
        var dlg = new SaveFileDialog
        {
            Filter = json ? "JSON|*.json" : "CSV|*.csv",
            FileName = $"idcards_{DateTime.Now:yyyyMMdd_HHmm}.{(json ? "json" : "csv")}"
        };
        if (dlg.ShowDialog() != true) return;
        var path = _svc.ExportRecords(dlg.FileName, json);
        SetStatus($"Exported {path}");
    }

    // ---- .idbackup file backup / restore (J-C) ----

    /// <summary>Test hooks: replace the modal dialogs.</summary>
    internal static Func<string?>? PickBackupSavePath;
    internal static Func<string?>? PickBackupOpenPath;
    internal static Func<IDForge.Core.Backup.IdBackup.Info, bool>? ConfirmBackupRestore;
    internal static Action<string>? OpenBackupDirAction;

    private string? PickSaveBackupPath()
    {
        if (PickBackupSavePath != null) return PickBackupSavePath();
        // Test-only seam: lets automation drive the save-file dialog by
        // injecting a path (mirrors IDFORGE_RESTORE_FILE in PickOpenBackupPath).
        var envPath = Environment.GetEnvironmentVariable("IDFORGE_BACKUP_FILE");
        if (!string.IsNullOrEmpty(envPath)) return envPath;
        var dlg = new SaveFileDialog
        {
            Title = "Back up IDForge data",
            Filter = "IDForge backup|*.idbackup",
            FileName = $"idforge_{DateTime.Now:yyyyMMdd_HHmm}.idbackup"
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private string? PickOpenBackupPath()
    {
        if (PickBackupOpenPath != null) return PickBackupOpenPath();
        // Automation hook: skip the common file dialog when a path is injected.
        var envPath = Environment.GetEnvironmentVariable("IDFORGE_RESTORE_FILE");
        if (!string.IsNullOrEmpty(envPath)) return envPath;
        var dlg = new OpenFileDialog
        {
            Title = "Restore IDForge backup",
            Filter = "IDForge backup|*.idbackup|All files|*.*",
            // Open in the backup folder so recent backups are one click away.
            InitialDirectory = Directory.Exists(_svc.BackupDir) ? _svc.BackupDir : null
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    internal void BackupToFileCore()
    {
        var path = PickSaveBackupPath();
        if (path == null) return;
        if (!path.EndsWith(IDForge.Core.Backup.IdBackup.Extension,
                StringComparison.OrdinalIgnoreCase))
            path += IDForge.Core.Backup.IdBackup.Extension;
        try
        {
            var info = _svc.BackupToFile(path, includeCardImages: true);
            AppSettings.LastBackupAt = DateTime.Now;
            RefreshDataDependentUi();
            // FIX 2: action results go to the transient status-bar message —
            // file name only, count only when above zero, folder via link.
            ShowStatusMessage(
                $"Backup saved: {Path.GetFileName(path)}" +
                (info.RecordCount > 0 ? $" — {info.RecordCount} card{(info.RecordCount == 1 ? "" : "s")}" : ""),
                folderPath: Path.GetDirectoryName(path));
        }
        catch (Exception ex)
        { IDForge.Dialogs.AppDialog.Error(this, "Back up", "Backup failed", ex.Message); }
    }

    private void BackupAs_Click(object sender, RoutedEventArgs e) => BackupToFileCore();
    private void BackupNowSettings_Click(object sender, RoutedEventArgs e) => BackupNowSafe();

    internal void RestoreFromFileCore()
    {
        var path = PickOpenBackupPath();
        if (path == null) return;
        RestoreBackupFile(path);
    }

    /// <summary>Validates, confirms and restores a specific .idbackup file —
    /// shared by "Restore from file…" and the Backup manager's row Restore.
    /// Returns true when the restore completed.</summary>
    internal bool RestoreBackupFile(string path)
    {
        IDForge.Core.Backup.IdBackup.Info info;
        try { info = _svc.InspectBackupFile(path); }
        catch (Exception ex)
        { IDForge.Dialogs.AppDialog.Error(this, "Restore", "Restore failed", ex.Message); return false; }

        // Phase 7: restore confirm shows a preview of what will change.
        var current = _svc.Store.AllEmployees().Count + _svc.Store.DeletedEmployees().Count;
        var body = Messages.RestoreBackupBody(path, info.CreatedAt,
            info.RecordCount, current) +
            $"\nRecords {info.RecordCount} · Photos {info.PhotoCount} · Card images {info.CardImageCount}";
        var ok = ConfirmBackupRestore?.Invoke(info)
            ?? IDForge.Dialogs.AppDialog.Confirm(this, "Restore backup",
                Messages.RestoreBackupHeading, body, "Back up, then restore",
                destructive: true);
        if (!ok) return false;
        try
        {
            _svc.RestoreFromFile(path);
            IDForge.Dialogs.AppDialog.Info(this, "Restore", Messages.RestoreCompleteHeading,
                Messages.RestoreCompleteBody + $"\n\nRestored: {path}");
            _selectedEmployee = null; _selectedIssue = null;
            RefreshRecords();
            RefreshBatchDerived();
            RefreshDataDependentUi();
            return true;
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("incomplete"))
        {
            // X15: restore refusal — list what is missing, nothing changed.
            var dlg = new IDForge.Dialogs.AppDialog
            {
                Owner = this, Title = "Restore backup",
                Heading = "This backup can't be restored"
            };
            dlg.SetBodyText(ex.Message);
            dlg.AddButton("OK", isDefault: true, isCancel: true);
            dlg.ShowDialog();
            return false;
        }
        catch (Exception ex)
        { IDForge.Dialogs.AppDialog.Error(this, "Restore", "Restore failed", ex.Message); return false; }
    }

    /// <summary>FIX 4: lists every backup file the cleanup would delete
    /// (everything except the newest 3 full .idbackup files), shows the size
    /// it frees, and deletes only after confirmation.</summary>
    private void DeleteOldBackups_Click(object sender, RoutedEventArgs e)
    {
        var (delete, keep) = _svc.PlanBackupCleanup();
        if (delete.Count == 0)
        {
            IDForge.Dialogs.AppDialog.Info(this, "Backups", "Nothing to delete",
                $"All {keep.Count} backup file{(keep.Count == 1 ? "" : "s")} are kept.");
            return;
        }
        var freed = delete.Sum(f => f.Bytes);
        // X17/§9.9: file list with name/size/date columns + total freed.
        var list = new ListView { MaxHeight = 220, Margin = new Thickness(0, 8, 0, 0) };
        list.View = new GridView();
        ((GridView)list.View).Columns.Add(new GridViewColumn
        { Header = "File", DisplayMemberBinding = new Binding("Name"), Width = 190 });
        ((GridView)list.View).Columns.Add(new GridViewColumn
        { Header = "Size", DisplayMemberBinding = new Binding("SizeLabel"), Width = 70 });
        ((GridView)list.View).Columns.Add(new GridViewColumn
        { Header = "Date", DisplayMemberBinding = new Binding("DateLabel"), Width = 90 });
        list.ItemsSource = delete
            .OrderByDescending(f => f.Modified)
            .Select(f => new
            {
                f.Name,
                SizeLabel = f.Bytes >= 1048576 ? $"{f.Bytes / 1048576.0:F1} MB" : $"{f.Bytes / 1024.0:F0} KB",
                DateLabel = f.Modified.ToString("dd/MM/yyyy")
            }).ToList();
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = $"These {delete.Count} file{(delete.Count == 1 ? "" : "s")} " +
                   $"({freed / 1048576.0:F1} MB) will be permanently deleted.",
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(list);
        body.Children.Add(new TextBlock
        {
            Text = "The newest 3 full backups are kept.",
            FontSize = 12, Margin = new Thickness(0, 8, 0, 0),
            Foreground = (Brush)FindResource("MutedBrush")
        });
        var dlgDel = new IDForge.Dialogs.AppDialog
        {
            Owner = this, Title = "Delete old backups",
            Heading = $"Delete {delete.Count} old backup file{(delete.Count == 1 ? "" : "s")}?"
        };
        dlgDel.SetBody(body);
        dlgDel.AddButton(Messages.CancelLabel, isCancel: true, isDefault: true);
        var delBtn = dlgDel.AddButton("Delete", () => dlgDel.CloseWith(true),
            style: (Style)FindResource("DestructiveOutlineButton"));
        dlgDel.ShowDialog();
        var ok = dlgDel.Result is true;
        if (!ok) return;
        var n = _svc.DeleteOldBackups();
        RefreshBackupCard();
        ShowStatusMessage($"Deleted {n} old backup file{(n == 1 ? "" : "s")} — freed {freed / 1048576.0:F1} MB",
            folderPath: _svc.BackupDir);
    }

    private void RestoreDb_Click(object sender, RoutedEventArgs e)
    {
        var w = new IDForge.Dialogs.BackupManagerWindow(_svc, this);
        w.ShowDialog();
        RefreshBackupCard();
    }

    internal static Func<bool>? ConfirmClearAll;

    internal void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        var records = _svc.Store.AllEmployees().Count + _svc.Store.DeletedEmployees().Count;
        var batches = _svc.Store.BatchSessions().Count;
        // Phase 7: destructive — Enter cancels until DELETE ALL is typed.
        var style = (Style)FindResource("DestructiveSolidButton");
        var ok = ConfirmClearAll?.Invoke()
            ?? IDForge.Dialogs.AppDialog.ConfirmTyped(this, "Clear all data",
                Messages.ClearAllHeading, Messages.ClearAllBody(records, batches),
                Messages.ClearAllTypePrompt, Messages.DeleteAllPhrase,
                "Clear all data", style);
        if (!ok) return;
        try
        {
            var backup = _svc.CreateSafetyBackup("before-clear-all");
            _svc.Store.ClearAll();
            _svc.Store.LogAudit(null, "clear-all", $"Deleted all records by {Environment.UserName}; backup: {backup}");
            ShowStatusMessage($"All records deleted — backup: {Path.GetFileName(backup)}",
                folderPath: Path.GetDirectoryName(backup));
            _selectedEmployee = null; _selectedIssue = null;
            RefreshRecords();
            // FIX 3/5: the form referenced records that no longer exist —
            // reset it and revalidate so no stale duplicate state survives.
            ClearNewCardForm();
            RefreshDataDependentUi();
        }
        catch (Exception ex)
        { IDForge.Dialogs.AppDialog.Error(this, "Clear all data", "Clear failed", ex.Message); }
    }

    // ---------------- batch ----------------
    // Stages (plan §2): import -> process photos -> review -> issue (per row).
    // Nothing is approved or issued without an operator action in ReviewWindow.

    // ---- header / saved batches / progress card (§2.1-2.2) ----

    /// <summary>"Saved HH:mm" — refreshed on every persisted change.</summary>
    private void MarkBatchSaved()
        => TxtSaved.Text = $"Saved {DateTime.Now:HH:mm}";

    /// <summary>Progress card: counts, 4-segment bar, legend (§2.2).
    /// Draft rows are legend-only; the bar shows Issued / Ready to review /
    /// Needs attention / Processing.</summary>
    private void UpdateProgressCard(List<BatchRow> active)
    {
        int issued = active.Count(r => r.Status == "Issued");
        int review = active.Count(r => r.Status == "NeedsReview");
        int attention = active.Count(r => r.Status is "Failed" or "NeedsPhoto");
        int processing = active.Count(r => r.Status == "Processing");
        int draft = active.Count(r => r.Status == "Draft");
        int skipped = active.Count(r => r.Status == "Skipped");

        if (active.Count == 0)
        {
            TxtIssuedCount.Text = "No rows yet";
            TxtRemaining.Text = "";
            PnlBatchLegend.Visibility = Visibility.Collapsed;
        }
        else
        {
            TxtIssuedCount.Text = $"{issued} of {active.Count} issued";
            var toReview = active.Count(r => r.Status is "NeedsReview" or "Draft" or "NeedsPhoto");
            TxtRemaining.Text = toReview > 0 ? $"— {toReview} to review" : "";
            PnlBatchLegend.Visibility = Visibility.Visible;
        }

        // star-width segments; a zero count collapses its column
        ColIssued.Width = new GridLength(issued, GridUnitType.Star);
        ColReview.Width = new GridLength(review, GridUnitType.Star);
        ColAttention.Width = new GridLength(attention, GridUnitType.Star);
        ColProcessing.Width = new GridLength(processing, GridUnitType.Star);

        PnlBatchLegend.Children.Clear();
        AddLegendItem("Issued", issued, "SuccessBrush");
        AddLegendItem("Ready to review", review, "PrimaryBrush");
        AddLegendItem("Needs attention", attention, "ErrorBrush");
        AddLegendItem("Processing photo", processing, "WarningBrush");
        AddLegendItem("Draft", draft, "SecondaryBrush", bordered: true);

        void AddLegendItem(string label, int count, string brushKey, bool bordered = false)
        {
            var sw = new StackPanel { Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 14, 4) };
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2),
                Background = (Brush)FindResource(brushKey),
                BorderBrush = bordered ? (Brush)FindResource("BorderBrush") : null,
                BorderThickness = bordered ? new Thickness(1) : new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            sw.Children.Add(dot);
            sw.Children.Add(new TextBlock
            {
                Text = $"{label} {count}", FontSize = 11,
                Foreground = (Brush)FindResource("SecondaryTextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });
            PnlBatchLegend.Children.Add(sw);
        }
    }

    /// <summary>Injectable name prompt for tests (rename / new batch).</summary>
    internal static Func<string, string, string?>? BatchNamePrompt;

    private string? PromptBatchName(string heading, string prompt, string initial)
        => BatchNamePrompt?.Invoke(heading, initial)
           ?? IDForge.Dialogs.AppDialog.PromptText(this, heading, heading, prompt, initial);

    private void BtnRenameBatch_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptBatchName("Rename batch", "Batch name:", BatchDisplayName);
        if (string.IsNullOrWhiteSpace(name)) return;
        _batchSessionName = name.Trim();
        if (_batchSessionId == 0)
            EnsureBatchSession(_batchSessionName);
        try { _svc.Store.RenameBatchSession(_batchSessionId, _batchSessionName); }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
        UpdateBatchSummary();
    }

    private void BtnNewBatch_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptBatchName("New batch", "Name this batch:", _svc.Store.NextDefaultBatchSessionName());
        if (string.IsNullOrWhiteSpace(name)) return;
        // Archive the current session, then start a fresh named one.
        if (_batchSessionId != 0)
        {
            try { _svc.Store.CompleteBatchSession(_batchSessionId); } catch { }
            _batchSessionId = 0;
        }
        ClearBatchRows();
        _batchSessionName = name.Trim();
        // create the session row now so the name is saved even with zero rows
        try { _batchSessionId = _svc.Store.CreateBatchSession(_batchSessionName); }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
        UpdateBatchSummary();
    }

    private void BtnBatches_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        List<IDForge.Core.Data.BatchSession> sessions;
        try { sessions = _svc.Store.RecentBatchSessionSummaries(15); }
        catch (Exception ex) { App.LogCrash(ex, notify: false); return; }
        var menu = new ContextMenu();
        if (sessions.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No saved batches", IsEnabled = false });
        }
        foreach (var s in sessions)
        {
            var item = new MenuItem
            {
                Header = $"{s.Name} — {s.RowCount} row{(s.RowCount == 1 ? "" : "s")} · {s.CreatedAt.LocalDateTime:dd/MM/yyyy HH:mm}" +
                    (s.Id == _batchSessionId ? "  (current)" : ""),
                Tag = s.Id,
                IsEnabled = s.Id != _batchSessionId
            };
            if (s.Status != "Open") item.Header = item.Header + " (completed)";
            item.Click += (_, _) => OpenBatchSession((long)item.Tag!);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = "Manage batches…" };
        manage.Click += (_, _) => OpenManageBatches();
        menu.Items.Add(manage);
        var rename = new MenuItem { Header = "Rename batch…" };
        rename.Click += (_, _) => BtnRenameBatch_Click(this, null!);
        menu.Items.Add(rename);
        var output = new MenuItem { Header = "Open output folder" };
        output.Click += (_, _) => BatchOpenOutput_Click(this, null!);
        menu.Items.Add(output);
        menu.PlacementTarget = btn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Opens the Manage batches window (full list, rename, delete).</summary>
    private void OpenManageBatches()
    {
        var dlg = new IDForge.Dialogs.ManageBatchesWindow(this, _svc.Store,
            _batchSessionId, OpenBatchSession, RefreshCurrentBatchName);
        dlg.ShowDialog();
        UpdateBatchSummary();
    }

    /// <summary>Re-reads the current session name after a rename in Manage batches.</summary>
    private void RefreshCurrentBatchName()
    {
        if (_batchSessionId == 0) return;
        var sess = _svc.Store.BatchSession(_batchSessionId);
        if (sess != null) _batchSessionName = sess.Name;
        UpdateBatchSummary();
    }

    /// <summary>Loads a saved batch session into the grid (Batches dropdown).</summary>
    internal void OpenBatchSession(long sessionId)
    {
        if (sessionId == _batchSessionId) return;
        var sess = _svc.Store.BatchSession(sessionId);
        if (sess == null) return;
        ClearBatchRows();
        _batchSessionId = sess.Id;
        _batchSessionName = sess.Name;
        foreach (var entry in _svc.Store.BatchRows(sess.Id))
        {
            var row = BatchRow.FromEntry(entry);
            HookRow(row);
            _batchRows.Add(row);
        }
        DgBatch.Items.Refresh();
        UpdateBatchSummary();
    }

    /// <summary>Removes all rows (disposing photo bitmaps) without touching the store.</summary>
    private void ClearBatchRows()
    {
        foreach (var r in _batchRows) { r.Cutout?.Dispose(); r.WindowImage?.Dispose(); }
        _batchRows.Clear();
    }

    // ---- grid row ops ----

    private void BatchAddRow_Click(object sender, RoutedEventArgs e)
    {
        var row = new BatchRow();
        HookRow(row);
        _batchRows.Add(row);
        PersistBatchRow(row);
    }

    internal void BatchDelRow_Click(object sender, RoutedEventArgs e)
    {
        if (DgBatch.SelectedItem is not BatchRow row) return;
        if (BatchRowHasContent(row) && !ConfirmRowRemoval(row)) return;
        if (row.RowId != 0)
        {
            try { _svc.Store.DeleteBatchRow(row.RowId); } catch { }
        }
        row.Cutout?.Dispose(); row.WindowImage?.Dispose();
        _batchRows.Remove(row);   // CollectionChanged -> UpdateBatchSummary (Fix L)
    }

    /// <summary>Content that makes a row worth confirming before removal.</summary>
    internal static bool BatchRowHasContent(BatchRow row) =>
        !string.IsNullOrWhiteSpace(row.Name) || !string.IsNullOrWhiteSpace(row.Uid)
        || !string.IsNullOrWhiteSpace(row.Position) || !string.IsNullOrWhiteSpace(row.PhotoPath);

    /// <summary>Injectable confirm for tests; default shows the Remove prompt.</summary>
    internal static Func<string, bool>? ConfirmRemoveRow;

    private bool ConfirmRowRemoval(BatchRow row)
    {
        var n = _batchRows.IndexOf(row) + 1;
        var label = string.IsNullOrWhiteSpace(row.Name) ? row.Uid : row.Name;
        var prompt = $"{Messages.RemoveRowHeading}\nRow {n}: {label}\n\n{Messages.RemoveRowBody}";
        if (ConfirmRemoveRow != null) return ConfirmRemoveRow(prompt);
        return IDForge.Dialogs.AppDialog.Confirm(this, "Remove row",
            Messages.RemoveRowHeading, $"Row {n}: {label}\n\n{Messages.RemoveRowBody}",
            "Remove", destructive: true);
    }

    private void BatchDupRow_Click(object sender, RoutedEventArgs e)
    {
        if (DgBatch.SelectedItem is not BatchRow row) return;
        var idx = _batchRows.IndexOf(row);
        var copy = new BatchRow
        {
            Uid = row.Uid, Name = row.Name, Blood = row.Blood, Position = row.Position,
            Contract = row.Contract, PrintDateText = row.PrintDateText, PhotoPath = row.PhotoPath
        };
        HookRow(copy);
        _batchRows.Insert(idx + 1, copy);
        PersistBatchRow(copy);
    }

    /// <summary>"Remove N selected" — deletes every checked row (§2.9).</summary>
    private void BatchRemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _batchRows.Where(r => r.IsSelected).ToList();
        if (targets.Count == 0) { BatchDelRow_Click(sender, e); return; }
        foreach (var row in targets)
        {
            if (BatchRowHasContent(row) && !ConfirmRowRemoval(row)) continue;
            if (row.RowId != 0)
            {
                try { _svc.Store.DeleteBatchRow(row.RowId); } catch { }
            }
            row.Cutout?.Dispose(); row.WindowImage?.Dispose();
            _batchRows.Remove(row);
        }
    }

    /// <summary>Placeholder click opens the file picker — nothing else does (§2.6).</summary>
    private void BatchPlaceholder_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is BatchRow row)
            OpenPhotoPickerFor(row);
    }

    /// <summary>"Add photo…" link in the Message column opens the same picker.</summary>
    private void BatchAddPhotoLink_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is BatchRow row)
            OpenPhotoPickerFor(row);
    }

    /// <summary>Thumbnail click toggles the preview/change/remove popover.</summary>
    private void BatchThumb_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement el || el.DataContext is not BatchRow) return;
        // The Popup is a sibling of the thumb Border inside the same cell grid.
        // ElementName bindings don't resolve inside DataTemplates, so the
        // placement target is assigned here instead.
        if (el.Parent is Panel cell && cell.Children.OfType<Popup>().FirstOrDefault() is { } popup)
        {
            popup.PlacementTarget = el;   // re-assign: DataGrid recycles row containers
            // Defer past the MouseLeftButtonUp dispatch — a StaysOpen=false popup
            // opened mid-event is immediately dismissed as an outside click.
            Dispatcher.BeginInvoke(() => popup.IsOpen = !popup.IsOpen);
        }
    }

    private void PopupChangePhoto_Click(object sender, RoutedEventArgs e)
    {
        ClosePhotoPopup(sender);
        if ((sender as FrameworkElement)?.DataContext is BatchRow row)
            OpenPhotoPickerFor(row);
    }

    private void PopupRemovePhoto_Click(object sender, RoutedEventArgs e)
    {
        ClosePhotoPopup(sender);
        if ((sender as FrameworkElement)?.DataContext is BatchRow row)
            RemovePhotoFor(row);
    }

    private static void ClosePhotoPopup(object sender)
    {
        // Walk up to the Popup's logical parent (the thumb grid) and close it.
        for (DependencyObject? d = sender as DependencyObject; d != null; d = LogicalTreeHelper.GetParent(d))
            if (d is Popup p) { p.IsOpen = false; return; }
    }

    /// <summary>Drops every processed-photo artefact so a new/removed photo is
    /// re-processed from scratch (no stale cutouts, thumbs or approvals).</summary>
    internal static void ResetPhotoProcessing(BatchRow row)
    {
        row.Cutout?.Dispose(); row.WindowImage?.Dispose();
        row.Cutout = null; row.WindowImage = null;
        row.CutoutPath = null; row.AutoTransform = null;
        row.BgMethod = null; row.Warning = null;
        row.Zoom = 1; row.OffsetX = 0; row.OffsetY = 0;
        row.Approved = false;
        row.ThumbKey = null;
    }

    /// <summary>Removes the row's photo and resets it to NeedsPhoto/Draft.</summary>
    internal void RemovePhotoFor(BatchRow row)
    {
        row.PhotoPath = null;
        ResetPhotoProcessing(row);
        row.Status = BatchRowHasContent(row) ? "NeedsPhoto" : "Draft";
        row.Error = "";
        PersistBatchRow(row);
    }

    private void OpenPhotoPickerFor(BatchRow row)
    {
        var dlg = new OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png", Title = "Select staff photo" };
        if (dlg.ShowDialog() == true)
        {
            row.PhotoPath = dlg.FileName;
            ResetPhotoProcessing(row);
            row.Status = "Draft"; row.Error = "";
            PersistBatchRow(row);
        }
    }

    private void BatchBrowse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BatchRow row) return;
        OpenPhotoPickerFor(row);
    }

    /// <summary>Parses pasted/imported text into rows. TSV or CSV, optional header.</summary>
    internal static List<BatchRow> ParseRows(string text, string? baseDir = null)
    {
        var data = BatchValidator.Parse(text);
        if (baseDir != null) BatchValidator.ResolvePaths(data, baseDir);
        return data.Select(d => new BatchRow
        {
            Uid = Core.Uid.Normalize(d.Uid) ?? d.Uid.Trim(), Name = d.Name, Blood = d.Blood, Position = d.Position,
            Contract = d.Contract,
            PrintDateText = string.IsNullOrWhiteSpace(d.PrintDateText)
                ? Validity.TodayInDhaka().ToString("yyyy-MM-dd") : d.PrintDateText,
            PhotoPath = d.PhotoPath
        }).ToList();
    }

    /// <summary>Test hook: replaces Clipboard.GetText for paste-rows.</summary>
    internal static Func<string?>? ClipboardTextOverride;

    private void BatchPaste_Click(object sender, RoutedEventArgs e)
    {
        var text = ClipboardTextOverride?.Invoke() ?? Clipboard.GetText();
        if (string.IsNullOrWhiteSpace(text))
        { IDForge.Dialogs.AppDialog.Info(this, "Paste rows", "Clipboard is empty",
            "Copy rows (name, ID, position…) to the clipboard first."); return; }
        var rows = ParseRows(text);
        foreach (var r in rows) { HookRow(r); _batchRows.Add(r); PersistBatchRow(r); }
        TxtBatchStatus.Text = $"Pasted {rows.Count} row(s).";
    }

    private void BatchImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV files|*.csv;*.txt|All files|*.*", Title = "Import batch CSV" };
        if (dlg.ShowDialog() != true) return;
        var rows = ParseRows(File.ReadAllText(dlg.FileName), Path.GetDirectoryName(dlg.FileName));
        foreach (var r in rows) { HookRow(r); _batchRows.Add(r); PersistBatchRow(r); }
        TxtBatchStatus.Text = $"Imported {rows.Count} row(s) from {Path.GetFileName(dlg.FileName)}.";
    }

    private void BatchExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "batch_rows.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Name,Position,EmployeeID,BloodGroup,ContractType,PrintDate,PhotoPath,Status\n");
        foreach (var r in _batchRows)
            sb.AppendLine(string.Join(",", new[] { r.Name, r.Position, r.Uid, r.Blood, r.Contract, r.PrintDateText, r.PhotoPath ?? "", r.Status }
                .Select(s => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s)));
        File.WriteAllText(dlg.FileName, sb.ToString());
        TxtBatchStatus.Text = $"Exported {_batchRows.Count} row(s) to {dlg.FileName}.";
    }

    private void DgBatch_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        try
        {
            // Normalize the UID column to digits as soon as the cell loses focus.
            if (e.Column.Header as string != "UID" || e.EditAction != DataGridEditAction.Commit) return;
            if (e.Row.Item is not BatchRow row) return;
            var tb = e.EditingElement as TextBox;
            var n = Core.Uid.Normalize(tb?.Text ?? row.Uid);
            if (n != null) row.Uid = n;
            // Refresh must run after the cell's edit transaction commits —
            // calling it here throws "Refresh is not allowed during an
            // AddNew or EditItem transaction" (this fired on Review clicks too,
            // since moving focus commits the edit first).
            Dispatcher.BeginInvoke(() =>
            {
                try { DgBatch.Items.Refresh(); }
                catch (Exception ex) { App.LogCrash(ex, notify: false); }
            });
        }
        catch (Exception ex) { App.LogCrash(ex, notify: false); }
    }

    /// <summary>I-B: the Employee/Employee ID cells are always-editable text
    /// boxes. Arrows/Enter still move between cells — Left/Right only leave the
    /// field at the caret boundary so normal caret movement is preserved.</summary>
    private void BatchText_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;
        var (dRow, dCol) = e.Key switch
        {
            Key.Up => (-1, 0),
            Key.Down => (1, 0),
            Key.Enter => (1, 0),
            Key.Left when tb.SelectionStart == 0 && tb.SelectionLength == 0 => (0, -1),
            Key.Right when tb.SelectionStart == tb.Text.Length && tb.SelectionLength == 0 => (0, 1),
            _ => (0, 0)
        };
        if (dRow == 0 && dCol == 0) return;
        e.Handled = true;
        tb.MoveFocus(new TraversalRequest(dCol < 0 ? FocusNavigationDirection.Left
            : dCol > 0 ? FocusNavigationDirection.Right
            : dRow < 0 ? FocusNavigationDirection.Up : FocusNavigationDirection.Down));
    }

    /// <summary>I-B: normalize the Employee ID to digits when the cell loses focus.</summary>
    private void BatchUid_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_closed) return;
        if (sender is TextBox tb && tb.DataContext is BatchRow row)
        {
            var n = Core.Uid.Normalize(tb.Text);
            if (n != null && n != row.Uid) row.Uid = n;
            RefreshBatchDerived();   // re-check UID conflicts on focus loss
        }
    }

    // ---------------- UID conflict actions ----------------

    /// <summary>"Use saved": fill the row from the saved record and make it a Re-issue.</summary>
    private void BatchUseSaved_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BatchRow row) return;
        var emp = row.UidConflictEmployee;
        if (emp == null) return;
        if (RowDiffersFromEmployee(row, emp) &&
            !IDForge.Dialogs.AppDialog.Confirm(this, "Replace your edits?", "Replace your edits?",
                "This row has edits that differ from the saved record.\n\nReplace your edits with the saved details?",
                "Replace", cancelText: "Keep mine"))
            return;
        ApplySavedEmployeeToRow(row, emp);
    }

    /// <summary>"Keep mine": keep the typed values; the row becomes Replace on issue.</summary>
    private void BatchKeepMine_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BatchRow row) return;
        row.UidConflictChoice = "mine";
        row.UidConflictChoiceForUid = Core.Uid.Normalize(row.Uid) ?? row.Uid;
        PersistBatchRow(row);
        RefreshBatchDerived();
    }

    /// <summary>True when the row's editable fields differ from the saved record.</summary>
    internal static bool RowDiffersFromEmployee(BatchRow row, IDForge.Core.Data.Employee emp)
    {
        static string N(string? s) => (s ?? "").Trim();
        static string FN(string? s) => string.IsNullOrWhiteSpace(s) ? "" : Path.GetFileName(s);
        return !string.Equals(N(row.Name), N(emp.Name), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(N(row.Position), N(emp.Position), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(N(row.Blood), N(emp.BloodGroup), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(N(row.Contract), N(emp.ContractType), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(FN(row.PhotoPath), FN(emp.PhotoPath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Fills name/position/blood/contract/photo from the saved record and
    /// marks the row Re-issue. Print date and re-issue reason stay with the
    /// Re-issue step; the saved record itself is not changed here.</summary>
    internal void ApplySavedEmployeeToRow(BatchRow row, IDForge.Core.Data.Employee emp)
    {
        row.Name = emp.Name ?? "";
        row.Position = emp.Position ?? "";
        row.Blood = string.IsNullOrWhiteSpace(emp.BloodGroup) ? row.Blood : emp.BloodGroup;
        row.Contract = string.IsNullOrWhiteSpace(emp.ContractType) ? row.Contract : emp.ContractType;
        var photo = EmployeePhotoFile(emp);
        if (photo != null) { row.PhotoPath = photo; ResetPhotoProcessing(row); }
        row.CardType = "Re-issue";
        row.UidConflictEmployee = null;
        row.UidConflictIssuedOn = "";
        row.UidConflict = "";
        row.UidConflictChoice = "saved";
        row.UidConflictChoiceForUid = Core.Uid.Normalize(row.Uid) ?? row.Uid;
        row.Error = "";
        PersistBatchRow(row);
        RefreshBatchDerived();
    }

    private static string? EmployeePhotoFile(IDForge.Core.Data.Employee emp)
    {
        var p = emp.PhotoPath;
        if (string.IsNullOrWhiteSpace(p)) return null;
        if (Path.IsPathRooted(p)) return File.Exists(p) ? p : null;
        var full = Path.Combine(Core.AppPaths.PhotosDir, p);
        return File.Exists(full) ? full : null;
    }

    // ---- review ----

    private void BatchReview_Click(object sender, RoutedEventArgs e)
    {
        // Open on the first row that needs review (same rule that enables the button).
        var first = _batchRows.FirstOrDefault(r =>
            r.Status is "NeedsReview" or "Draft" or "NeedsPhoto");
        OpenReview(first);
    }

    /// <summary>H-B: the click that dismisses an open dropdown popup is
    /// swallowed, so clicking a second combo used to need a double-click.
    /// When a batch combo's popup closes, reopen whichever combo is under the
    /// pointer — one click now opens it.</summary>
    private void BatchCellCombo_Closed(object sender, EventArgs e)
    {
        if (sender is not ComboBox closed) return;
        var pos = Mouse.GetPosition(DgBatch);
        Dispatcher.BeginInvoke(() => TryOpenComboUnderMouse(closed, pos),
            DispatcherPriority.Input);
    }

    /// <summary>Opens the combo under <paramref name="posInGrid"/> unless it is
    /// the one that just closed. Internal for tests.</summary>
    internal void TryOpenComboUnderMouse(ComboBox closed, Point posInGrid)
    {
        if (DgBatch.InputHitTest(posInGrid) is not DependencyObject hit) return;
        for (var cur = hit; cur != null && cur != DgBatch; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is ComboBox cb)
            {
                if (!ReferenceEquals(cb, closed) && !cb.IsDropDownOpen)
                    cb.IsDropDownOpen = true;
                return;
            }
        }
    }

    private void OpenReview(BatchRow? startAt)
    {
        try
        {
            if (_batchRows.Count == 0)
            { IDForge.Dialogs.AppDialog.Info(this, "Batch", "No rows yet", "Add rows first."); return; }
            var win = new ReviewWindow(this, _batchRows, startAt);
            win.Owner = this;
            win.ShowDialog();
            DgBatch.Items.Refresh();
            UpdateBatchSummary();
        }
        catch (Exception ex)
        {
            App.LogCrash(ex, notify: false);
            IDForge.Dialogs.AppDialog.Error(this, "Review", "Review failed",
                $"Could not open review: {ex.Message}");
        }
    }

    internal void UpdateBatchSummary()
    {
        if (_closed) return;   // store may be disposed during shutdown
        // H-B: empty rows (no content) don't count toward any tally.
        var active = _batchRows.Where(BatchRowHasContent).ToList();
        int issued = active.Count(r => r.Status == "Issued");
        int review = active.Count(r => r.Status is "NeedsReview" or "Draft" or "NeedsPhoto");
        int failed = active.Count(r => r.Status == "Failed");
        int skipped = active.Count(r => r.Status == "Skipped");
        TxtBatchStatus.Text = $"Ready to review: {review}, Issued: {issued}, Failed: {failed}" +
            (skipped > 0 ? $", Skipped: {skipped}" : "");
        TxtBatchName.Text = BatchDisplayName;
        TxtBatchCounts.Text = BatchCountsText();
        TxtEmployeeCount.Text = $"{active.Count} employee{(active.Count == 1 ? "" : "s")}";
        UpdateBatchChips();
        UpdateBatchFooter();
        UpdateProgressCard(active);
        UpdateTitle();
        RefreshBatchThumbs();
        RefreshBatchDerived();
        UpdateReviewButton();
        UpdateIssueBatchButton();
        // Auto-complete the session when every content row reached a terminal state.
        if (_batchSessionId != 0 && active.Count > 0 &&
            active.All(r => r.Status is "Issued" or "Skipped"))
        {
            try { _svc.Store.CompleteBatchSession(_batchSessionId); _batchSessionId = 0; } catch { }
        }
        UpdateBatchBadge();
        // §2.7: keep the pill spinner turning only while a row is processing.
        var spinning = active.Any(r => r.StatusPillSpinning);
        if (spinning != _batchSpinning)
        {
            _batchSpinning = spinning;
            if (spinning) _spinnerTimer.Start(); else _spinnerTimer.Stop();
        }
    }

    /// <summary>
    /// Employee-cell thumbnails (§2.6): window image > cutout > cutout file >
    /// photo file, decoded once per (paths, bitmaps) key and cached on the row.
    /// </summary>
    private void RefreshBatchThumbs()
    {
        foreach (var row in _batchRows)
        {
            var key = (row.PhotoPath, row.CutoutPath, row.WindowImage, row.Cutout);
            if (key == row.ThumbKey) continue;
            row.ThumbKey = key;
            SKBitmap? bmp = row.WindowImage ?? row.Cutout;
            if (bmp == null && !string.IsNullOrWhiteSpace(row.CutoutPath))
            {
                try { bmp = SKBitmap.Decode(row.CutoutPath); } catch { }
            }
            if (bmp == null && !string.IsNullOrWhiteSpace(row.PhotoPath))
            {
                try { bmp = SKBitmap.Decode(row.PhotoPath); } catch { }
            }
            row.SetThumb(SKBitmapToThumb(bmp));
            row.SetPreview(SKBitmapToThumb(bmp, 320));   // ~160x192 @2x for the popover
        }
    }

    private static System.Windows.Media.ImageSource? SKBitmapToThumb(SKBitmap? bmp, int maxSize = 112)
    {
        if (bmp == null) return null;
        SKBitmap? resized = null;
        try
        {
            var use = bmp;
            var max = Math.Max(bmp.Width, bmp.Height);
            if (max > maxSize)   // 28x32 @2x + headroom (320 for the popover preview)
            {
                var s = (double)maxSize / max;
                resized = bmp.Resize(new SKImageInfo(
                    Math.Max(1, (int)(bmp.Width * s)), Math.Max(1, (int)(bmp.Height * s))),
                    SKSamplingOptions.Default);
                if (resized != null) use = resized;
            }
            using var img = SKImage.FromBitmap(use);
            using var data = img.Encode(SKEncodedImageFormat.Png, 80);
            using var ms = new MemoryStream();
            data.SaveTo(ms);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
        finally { resized?.Dispose(); }
    }

    /// <summary>
    /// Fills the read-only grid columns that need store lookups: row numbers,
    /// New card/Re-issue card type with the replaced-issue date, the Message
    /// column (error + re-issue note + within-batch duplicate flag).
    /// </summary>
    private void RefreshBatchDerived()
    {
        if (_closed) return;
        var empCache = new Dictionary<string, IDForge.Core.Data.Employee?>(StringComparer.OrdinalIgnoreCase);
        var delCache = new Dictionary<string, IDForge.Core.Data.Employee?>(StringComparer.OrdinalIgnoreCase);
        IDForge.Core.Data.Employee? EmpFor(string uid)
        {
            var n = Core.Uid.Normalize(uid);
            if (n == null) return null;
            if (!empCache.TryGetValue(n, out var emp))
            {
                emp = _svc.Store.FindEmployeeByUid(n);
                empCache[n] = emp;
            }
            return emp;
        }
        // Burned UIDs: employees that exist only as deleted records.
        IDForge.Core.Data.Employee? DeletedFor(string uid)
        {
            var n = Core.Uid.Normalize(uid);
            if (n == null) return null;
            if (!delCache.TryGetValue(n, out var emp))
            {
                var any = _svc.Store.FindEmployeeByUidIncludingDeleted(n);
                emp = any?.IsDeleted == true ? any : null;
                delCache[n] = emp;
            }
            return emp;
        }

        // first occurrence row number per normalized uid, for duplicate flags
        var firstRow = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dupOf = new Dictionary<BatchRow, int>();
        for (int i = 0; i < _batchRows.Count; i++)
        {
            var r = _batchRows[i];
            r.RowNumber = i + 1;
            var n = Core.Uid.Normalize(r.Uid);
            if (n == null) continue;
            if (firstRow.TryGetValue(n, out var first)) dupOf[r] = first;
            else firstRow[n] = i + 1;
        }

        foreach (var r in _batchRows)
        {
            var emp = EmpFor(r.Uid);
            var issue = emp != null ? _svc.Store.LatestIssue(emp.Id) : null;

            // UID conflict state: duplicate in batch > existing record > burned UID.
            string rawConflict;
            IDForge.Core.Data.Employee? conflictEmp = null;
            var conflictOn = "";
            if (dupOf.ContainsKey(r)) { rawConflict = "duplicate"; }
            else if (emp != null) { rawConflict = "existing"; conflictEmp = emp; conflictOn = issue?.IssuedAt.LocalDateTime.ToString("d MMM yyyy") ?? ""; }
            else if (DeletedFor(r.Uid) != null) { rawConflict = "burned"; }
            else rawConflict = "";
            // A choice only applies to the UID it was made for — editing the ID,
            // or the conflict disappearing entirely, resets it.
            var uidNow = Core.Uid.Normalize(r.Uid);
            if ((r.UidConflictChoiceForUid.Length > 0 && !string.Equals(uidNow, r.UidConflictChoiceForUid, StringComparison.OrdinalIgnoreCase))
                || rawConflict.Length == 0)
            { r.UidConflictChoice = ""; r.UidConflictChoiceForUid = ""; }
            // "Use saved" resolves the conflict for this UID: it stays a Re-issue
            // even though the record still exists.
            var conflict = rawConflict == "existing" && r.UidConflictChoice == "saved" ? "" : rawConflict;
            if (conflict != r.UidConflict || !ReferenceEquals(conflictEmp, r.UidConflictEmployee))
            {
                r.UidConflictEmployee = conflictEmp;
                r.UidConflictIssuedOn = conflictOn;
                r.UidConflict = conflict;
            }

            // CardType: an unresolved existing-UID conflict stays "New card" until
            // the operator picks Use saved (Re-issue) or Keep mine (Replace on issue).
            if (r.UidConflictChoice == "mine" && r.UidConflict.Length > 0) r.CardType = "Replace on issue";
            else if (r.UidConflict == "existing" && r.UidConflictChoice.Length == 0) r.CardType = "New card";
            else r.CardType = emp != null ? "Re-issue" : "New card";
            // §2.8 / decision 12: re-issue shows previous and new validity dates.
            r.ReplacesText = issue != null
                ? $"Replaces card issued {issue.IssuedAt:dd/MM/yyyy}. " +
                  $"New validity until {Validity.CalculateValidUntil(r.PrintDate, r.Contract):dd/MM/yyyy}."
                : "";
            // Draft/NeedsPhoto rows list what is still missing instead of an error.
            // H-B: a row with no content at all shows no Message.
            var lead = r.Error;
            if (r.UidInvalid) lead = "Employee ID can only contain letters and digits (4–15).";
            if (BatchRowHasContent(r) && r.Status is "Draft" or "NeedsPhoto")
            {
                var missing = new List<string>();
                if (string.IsNullOrWhiteSpace(r.Name)) missing.Add("name");
                if (string.IsNullOrWhiteSpace(r.Uid)) missing.Add("ID");
                if (string.IsNullOrWhiteSpace(r.Position)) missing.Add("position");
                if (string.IsNullOrWhiteSpace(r.PhotoPath)) missing.Add("photo");
                if (missing.Count > 0 && string.IsNullOrEmpty(lead))
                    lead = $"Missing: {string.Join(", ", missing)}";
            }
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(lead)) parts.Add(lead);
            if (HasMixedCapitals(r.Name)) parts.Add("Mixed capitals, check spelling");
            if (r.ReplacesText.Length > 0) parts.Add(r.ReplacesText);
            if (dupOf.TryGetValue(r, out var first)) parts.Add($"Duplicate of row {first}");
            r.Message = string.Join(" · ", parts);

            // Employee-cell photo placeholder (§2.6): red dashed when the row
            // needs a photo, grey for Draft rows, none once a thumb exists.
            var kind = r.ShowThumb ? 0
                : r.Status is "Issued" or "Skipped" ? 0
                : r.Status == "Draft" ? 2
                : 1;
            r.SetPhotoPlaceholderKind(kind);
            r.SetShowAddPhotoLink(kind == 1);
        }
    }

    /// <summary>
    /// Display name for a batch session. Legacy default names "Batch yyyy-MM-dd HH:mm"
    /// render as "d MMM yyyy" (e.g. "1 Dec 2026") — the same name
    /// CardStore.NextDefaultBatchSessionName produces for new sessions.
    /// Named batches pass through unchanged.
    /// </summary>
    private static string FormatBatchName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "Batch";
        var m = System.Text.RegularExpressions.Regex.Match(
            name, @"^Batch\s+(\d{4})-(\d{2})-(\d{2})");
        if (m.Success
            && DateTime.TryParseExact(
                $"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value}",
                "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d))
            return d.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
        return name;
    }

    private string _batchSearch = "";

    private bool BatchRowFilter(object o)
    {
        if (o is not BatchRow r) return false;
        var chip = _batchFilter switch
        {
            "attention" => r.Status is "Failed" or "NeedsPhoto",
            "review" => r.Status == "NeedsReview",
            "issued" => r.Status == "Issued",
            "reissue" => r.CardType == "Re-issue",
            _ => true,
        };
        if (!chip) return false;
        if (_batchSearch.Length > 0)
        {
            var q = _batchSearch;
            var hit = (r.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || (r.Uid?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!hit) return false;
        }
        return true;
    }

    /// <summary>Chip labels carry live counts that match the grid (§2.4).</summary>
    private void UpdateBatchChips()
    {
        int Count(Func<BatchRow, bool> pred) => _batchRows.Count(pred);
        ChkFilterAll.Content = $"All {_batchRows.Count}";
        ChkFilterAttention.Content = $"Needs attention {Count(r => r.Status is "Failed" or "NeedsPhoto")}";
        ChkFilterReview.Content = $"Ready to review {Count(r => r.Status == "NeedsReview")}";
        ChkFilterIssued.Content = $"Issued {Count(r => r.Status == "Issued")}";
        ChkFilterReissue.Content = $"Re-issues {Count(r => r.CardType == "Re-issue")}";
    }

    private void TxtBatchSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _batchSearch = TxtBatchSearch.Text.Trim();
        TxtSearchHint.Visibility = _batchSearch.Length == 0
            ? Visibility.Visible : Visibility.Collapsed;
        CollectionViewSource.GetDefaultView(_batchRows)?.Refresh();
        UpdateBatchFooter();
    }

    private void TxtBatchSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            TxtBatchSearch.Text = "";
            e.Handled = true;
        }
    }

    /// <summary>Footer line (§2.9): "Showing N of M · K selected" only while a
    /// filter chip other than All or a search is active; otherwise the
    /// selected count alone, or nothing.</summary>
    private void UpdateBatchFooter()
    {
        if (TxtBatchShowing == null) return;   // fires during InitializeComponent
        var filtered = _batchFilter != "all" || _batchSearch.Length > 0;
        var view = CollectionViewSource.GetDefaultView(_batchRows);
        var shown = filtered ? view?.Cast<BatchRow>().Count() ?? 0 : 0;
        var sel = _batchRows.Count(r => r.IsSelected);
        var parts = new List<string>();
        if (filtered) parts.Add($"Showing {shown} of {_batchRows.Count}");
        if (sel > 0) parts.Add($"{sel} selected");
        TxtBatchShowing.Text = string.Join(" · ", parts);
        TxtRemoveLabel.Text = sel > 0 ? $"Remove {sel} selected" : "Remove selected";
        BtnRemoveSelected.IsEnabled = sel > 0;
        if (ChkBatchSelectAll != null && _batchRows.Count > 0)
            ChkBatchSelectAll.IsChecked = sel == _batchRows.Count;
    }

    private void BatchSelectAll_Click(object sender, RoutedEventArgs e)
    {
        var on = ChkBatchSelectAll.IsChecked == true;
        foreach (var r in _batchRows) r.IsSelected = on;
        UpdateBatchFooter();
    }

    /// <summary>§3: below 1100 px the progress card stacks Review under the counts.</summary>
    private void UpdateBatchProgressLayout()
    {
        if (GridBatchProgress == null || PnlBatchReview == null || PnlCountsBlock == null) return;
        var narrow = ActualWidth < 1100;
        Grid.SetRow(PnlBatchReview, narrow ? 1 : 0);
        Grid.SetColumn(PnlBatchReview, narrow ? 0 : 1);
        Grid.SetColumnSpan(PnlCountsBlock, narrow ? 2 : 1);
        PnlBatchReview.HorizontalAlignment = narrow
            ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        PnlBatchReview.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(16, 0, 0, 0);
    }

    /// <summary>§3: the search box drops below the buttons at narrow widths.</summary>
    private void UpdateBatchToolbarLayout()
    {
        var narrow = PnlBatchToolbar.ActualWidth < 1050;
        if (narrow)
        {
            Grid.SetRow(PnlBatchSearch, 1);
            Grid.SetColumn(PnlBatchSearch, 0);
            Grid.SetColumnSpan(PnlBatchSearch, 2);
            PnlBatchSearch.HorizontalAlignment = HorizontalAlignment.Left;
            PnlBatchSearch.Margin = new Thickness(0, 8, 0, 0);
        }
        else
        {
            Grid.SetRow(PnlBatchSearch, 0);
            Grid.SetColumn(PnlBatchSearch, 1);
            Grid.SetColumnSpan(PnlBatchSearch, 1);
            PnlBatchSearch.HorizontalAlignment = HorizontalAlignment.Stretch;
            PnlBatchSearch.Margin = new Thickness(12, 0, 0, 0);
        }
    }

    private void BatchFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag })
        {
            _batchFilter = tag;
            // Checked can fire during InitializeComponent before the view exists.
            CollectionViewSource.GetDefaultView(_batchRows)?.Refresh();
            UpdateBatchFooter();
        }
    }

    /// <summary>Counts line: "3 issued, 5 to review, 1 failed" — "All rows done" at the end.</summary>
    private string BatchCountsText()
    {
        // I-B: rows with no content don't count and show no Message.
        var rows = _batchRows.Where(BatchRowHasContent).ToList();
        // I-C: rows exist but all are empty -> prompt for details, not "No rows yet".
        if (rows.Count == 0) return _batchRows.Count == 0 ? "No rows yet" : "Add details to begin";
        if (rows.All(r => r.Status is "Issued" or "Skipped")) return "All rows done";
        var parts = new List<string>();
        var issued = rows.Count(r => r.Status == "Issued");
        var review = rows.Count(r => r.Status is "NeedsReview" or "Draft" or "NeedsPhoto");
        var failed = rows.Count(r => r.Status == "Failed");
        var skipped = rows.Count(r => r.Status == "Skipped");
        if (issued > 0) parts.Add($"{issued} issued");
        if (review > 0) parts.Add($"{review} to review");
        if (failed > 0) parts.Add($"{failed} failed");
        if (skipped > 0) parts.Add($"{skipped} skipped");
        return string.Join(", ", parts);
    }

    /// <summary>Review opens on the first row that needs review; disabled with a reason otherwise.</summary>
    private void UpdateReviewButton()
    {
        var first = _batchRows.FirstOrDefault(r => BatchRowHasContent(r) && NeedsReview(r));
        BtnReview.IsEnabled = first != null;
        // §2.2: enabled hint explains what the button does; disabled shows why.
        TxtReviewReason.Text = first != null
            ? "Opens the first card that needs review"
            : _batchRows.Count == 0 ? "Add rows to begin" : "No rows to review";

        static bool NeedsReview(BatchRow r) => r.Status is "NeedsReview" or "Draft" or "NeedsPhoto";
    }

    // ---- issue batch (override 5) ----

    private bool _batchIssuing;

    /// <summary>Test hooks: replace the modal confirm/result dialogs.</summary>
    internal static Func<Window, string, string, string, string, bool>? BatchIssueConfirmOverride;
    internal static Action<string, string>? BatchIssueResultOverride;

    /// <summary>Rows the batch issue will pick up: content rows approved in
    /// Review that have not reached a terminal state yet.</summary>
    internal List<BatchRow> IssueBatchTargets() => _batchRows
        .Where(r => BatchRowHasContent(r) && r.Approved
            && r.Status is not ("Issued" or "Skipped"))
        .ToList();

    /// <summary>Content rows still needing a decision before Issue batch unlocks.</summary>
    internal int IssueBatchPendingCount() => _batchRows.Count(r =>
        BatchRowHasContent(r) && r.Status is not ("Issued" or "Skipped") && !r.Approved);

    /// <summary>Override 5 gate: enabled only when every content row is approved
    /// or skipped (issued rows are already done). Hint explains the lock.</summary>
    private void UpdateIssueBatchButton()
    {
        if (BtnIssueBatch == null) return;
        var targets = IssueBatchTargets().Count;
        var pending = IssueBatchPendingCount();
        var needsAttention = _batchRows.Count(r => BatchRowHasContent(r)
            && r.ReviewState == "NeedsAttention" && r.Status is not ("Issued" or "Skipped"));
        BtnIssueBatch.IsEnabled = !_batchIssuing && targets > 0 && pending == 0 && needsAttention == 0;
        TxtIssueBatchN.Text = targets.ToString();
        TxtIssueBatchHint.Text = BtnIssueBatch.IsEnabled
            ? ""
            : needsAttention > 0 ? $"{needsAttention} row{(needsAttention == 1 ? "" : "s")} need attention"
            : $"Approve or skip {pending} more to unlock";
        // Tooltip must never be empty: enabled -> what it does, disabled ->
        // the lock reason (an empty string renders a blank tooltip box).
        BtnIssueBatch.ToolTip = BtnIssueBatch.IsEnabled
            ? $"Issue the {targets} approved card{(targets == 1 ? "" : "s")} in one batch (Ctrl+Shift+I)"
            : _batchIssuing ? "Issuing approved cards…"
            : needsAttention > 0 ? $"{needsAttention} row{(needsAttention == 1 ? "" : "s")} need attention — re-issue or skip first"
            : pending > 0
                ? $"Approve or skip {pending} more to unlock"
                : "No approved cards to issue";
    }

    // ---------------- replace-on-issue dialog ----------------

    internal enum ReplaceChoice { Replace, UseSaved, Cancel }

    /// <summary>Test hook: replaces the modal Replace dialog. Return null to show it.</summary>
    internal static Func<BatchRow, ReplaceChoice?>? ReplaceChoiceOverride;

    private IDForge.Core.Data.Employee? FindLiveEmployee(string uid)
    {
        var n = Core.Uid.Normalize(uid);
        return n != null ? _svc.Store.FindEmployeeByUid(n) : null;
    }

    /// <summary>"Replace existing record?" — Field | Saved | New table with only the
    /// changed fields. Cancel is the default (Enter cancels).</summary>
    internal async Task<ReplaceChoice> ConfirmReplaceOnIssueAsync(BatchRow row, Window owner)
    {
        if (ReplaceChoiceOverride != null)
        {
            var o = ReplaceChoiceOverride(row);
            if (o.HasValue) return o.Value;
        }
        var emp = row.UidConflictEmployee ?? FindLiveEmployee(row.Uid);
        if (emp == null) return ReplaceChoice.Cancel;
        var dlg = new IDForge.Dialogs.AppDialog
        {
            Owner = owner, Title = "Replace existing record?",
            Heading = "Replace existing record?"
        };
        dlg.SetBody(BuildReplaceDiffBody(row, emp));
        var result = ReplaceChoice.Cancel;
        dlg.AddButton("Cancel", isCancel: true, isDefault: true,
            onClick: () => dlg.CloseWith(false));
        dlg.AddButton("Use saved", onClick: () => { result = ReplaceChoice.UseSaved; dlg.CloseWith(true); });
        dlg.AddButton("Replace", onClick: () => { result = ReplaceChoice.Replace; dlg.CloseWith(true); });
        dlg.ShowDialog();
        return result;
    }

    /// <summary>Body for the replace dialog: sentence + Field|Saved|New grid of
    /// changed fields only (new values highlighted).</summary>
    private static UIElement BuildReplaceDiffBody(BatchRow row, IDForge.Core.Data.Employee emp)
    {
        static string N(string? s) => (s ?? "").Trim();
        static string FN(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : Path.GetFileName(s);
        static bool Diff(string? a, string? b) =>
            !string.Equals(N(a), N(b), StringComparison.OrdinalIgnoreCase);
        var fields = new List<(string Field, string Saved, string Neu)>();
        if (Diff(row.Name, emp.Name)) fields.Add(("Name", N(emp.Name), N(row.Name)));
        if (Diff(row.Position, emp.Position)) fields.Add(("Position", N(emp.Position), N(row.Position)));
        if (Diff(row.Blood, emp.BloodGroup)) fields.Add(("Blood group", N(emp.BloodGroup), N(row.Blood)));
        if (Diff(row.Contract, emp.ContractType)) fields.Add(("Contract type", N(emp.ContractType), N(row.Contract)));
        if (Diff(FN(row.PhotoPath), FN(emp.PhotoPath))) fields.Add(("Photo", FN(emp.PhotoPath), FN(row.PhotoPath)));

        var root = new StackPanel();
        root.Children.Add(new TextBlock
        {
            Text = $"ID {row.Uid} already has a card. Your details will replace it.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int r = 0; r < fields.Count; r++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] heads = { "Field", "Saved", "New" };
        for (int c = 0; c < 3; c++)
        {
            var h = new TextBlock { Text = heads[c], FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 4) };
            Grid.SetRow(h, 0); Grid.SetColumn(h, c);
            table.Children.Add(h);
        }
        int ri = 1;
        foreach (var (f, saved, neu) in fields)
        {
            var c0 = new TextBlock { Text = f, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
            var c1 = new TextBlock { Text = saved, Margin = new Thickness(0, 0, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
            var c2 = new TextBlock
            {
                Text = neu, Margin = new Thickness(0, 0, 8, 4), FontWeight = FontWeights.SemiBold,
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0xD9, 0x77, 0x06)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            foreach (var (tb, col) in new[] { (c0, 0), (c1, 1), (c2, 2) })
            { Grid.SetRow(tb, ri); Grid.SetColumn(tb, col); table.Children.Add(tb); }
            ri++;
        }
        root.Children.Add(table);
        return root;
    }

    /// <summary>Writes a History (AuditLog) row keeping the employee's current
    /// details before a Replace-on-issue overwrites them.</summary>
    internal void SnapshotEmployeeBeforeReplace(BatchRow row)
    {
        var emp = FindLiveEmployee(row.Uid);
        if (emp == null) return;
        var detail = $"name={emp.Name}; position={emp.Position}; blood={emp.BloodGroup}; " +
            $"contract={emp.ContractType}; photo={Path.GetFileName(emp.PhotoPath ?? "")}";
        _svc.Store.LogAudit(emp.Id, "replace", $"Replaced saved details on issue (uid {emp.Uid}): {detail}");
    }

    /// <summary>Shows the §9.3 issue-batch dialog modally; test seam keeps the
    /// override path above. Returns true when the operator confirmed.</summary>
    private bool ShowIssueBatchDialog(Window owner, int total, int newCount,
        int reissueCount, List<string> reissueNames)
    {
        var dlg = new IDForge.Dialogs.IssueBatchDialog(
            BatchDisplayName, total, newCount, reissueCount, reissueNames)
        { Owner = owner.IsLoaded ? owner : null };
        return dlg.ShowDialog() == true;
    }

    private async void BtnIssueBatch_Click(object sender, RoutedEventArgs e)
        => await IssueApprovedRowsAsync();

    /// <summary>
    /// Issues every approved row through the single issue path, one confirmation
    /// up front (override 5). Each row still commits in its own DB transaction —
    /// a failure marks that row Failed and the rest continue.
    /// </summary>
    internal async Task IssueApprovedRowsAsync(Window? dialogOwner = null)
    {
        var targets = IssueBatchTargets();
        if (targets.Count == 0 || _batchIssuing) return;
        var dlgOwner = dialogOwner ?? this;
        // §4.1/§9.3 (X10): counts + mandatory re-issue tick when present.
        var reissueRows = targets.Where(r =>
            r.CardType is "Re-issue" or "Replace on issue").ToList();
        var reissueNames = reissueRows.Select(r =>
            $"• {(string.IsNullOrWhiteSpace(r.Name) ? r.Uid : $"{r.Name} ({r.Uid})")}").ToList();
        var confirmed = BatchIssueConfirmOverride?.Invoke(dlgOwner, "Issue batch",
            $"Issue {targets.Count} card{(targets.Count == 1 ? "" : "s")} at once?",
            $"Approved rows will be issued.\nRows that fail stay in the batch as Failed.",
            "Issue batch")
            ?? ShowIssueBatchDialog(dlgOwner, targets.Count,
                targets.Count - reissueRows.Count, reissueRows.Count, reissueNames);
        if (!confirmed) return;
        if (!EnsureIssueOutputFolder(dlgOwner)) return;

        _batchIssuing = true;
        UpdateIssueBatchButton();
        var issued = 0;
        var failures = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var row in targets)
            {
                // "Replace on issue" rows confirm the record replacement one at a
                // time, in row order, before anything is issued for them.
                if (row.CardType == "Replace on issue")
                {
                    var choice = await ConfirmReplaceOnIssueAsync(row, dlgOwner);
                    if (choice == ReplaceChoice.UseSaved)
                    {
                        var savedEmp = row.UidConflictEmployee
                            ?? FindLiveEmployee(row.Uid);
                        if (savedEmp != null) ApplySavedEmployeeToRow(row, savedEmp);
                        break;   // batch stops; the row waits for the Re-issue step
                    }
                    if (choice == ReplaceChoice.Cancel) break;   // row stays Replace on issue
                    SnapshotEmployeeBeforeReplace(row);          // History keeps the old details
                }
                var err = ValidateBatchRow(row, seen);
                if (err == null && row.Cutout == null)
                    err = "photo not processed";
                if (err != null)
                {
                    row.Status = "Failed"; row.Error = err;
                    PersistBatchRow(row);
                    failures.Add($"{(string.IsNullOrWhiteSpace(row.Name) ? row.Uid : row.Name)}: {err}");
                    continue;
                }
                row.AttemptCount++;
                PersistBatchRow(row);   // stable RowId/attempt for the idempotency key
                var key = $"batchrow:{row.RowId}:attempt:{row.AttemptCount}";
                var outcome = await IssueBatchRowAsync(row, key);
                if (_closed) return;
                if (outcome.Success)
                {
                    row.Status = "Issued"; row.Error = "";
                    row.CardIssueId = outcome.Issue?.Id;
                    row.Approved = false;   // consumed
                    issued++;
                    // D18: batch issues land in the record's history timeline too.
                    if (outcome.Issue != null)
                        _svc.Store.LogAudit(outcome.Issue.EmployeeId, "issue",
                            $"Issued v{outcome.Issue.Version} via batch");
                }
                else
                {
                    row.Status = "Failed";
                    row.Error = outcome.Error ?? "unknown";
                    failures.Add($"{(string.IsNullOrWhiteSpace(row.Name) ? row.Uid : row.Name)}: {outcome.Error ?? "unknown"}");
                }
                PersistBatchRow(row);
                DgBatch.Items.Refresh();
                UpdateProgressCard(_batchRows.Where(BatchRowHasContent).ToList());
            }
        }
        finally
        {
            _batchIssuing = false;
            UpdateBatchSummary();
            UpdateIssueBatchButton();
        }
        RefreshRecordsPublic();
        if (BatchIssueResultOverride != null)
        {
            BatchIssueResultOverride(
                failures.Count == 0 ? "Batch issued" : "Batch issued",
                failures.Count == 0
                    ? $"Issued {issued} card{(issued == 1 ? "" : "s")}."
                    : $"Issued {issued} of {targets.Count} card{(targets.Count == 1 ? "" : "s")}.\n" +
                      string.Join("\n", failures.Take(10)));
            return;
        }
        // §4.1 batch issued result: "<n> cards issued, <m> not issued" with
        // per-card reasons + Open folder / Close / Fix buttons.
        var dlgRes = new IDForge.Dialogs.AppDialog
        {
            Owner = dlgOwner, Title = "Batch issued",
            Heading = failures.Count == 0
                ? $"{issued} card{(issued == 1 ? "" : "s")} issued"
                : $"{issued} card{(issued == 1 ? "" : "s")} issued, {failures.Count} not issued"
        };
        var bodyPanel = new StackPanel();
        if (failures.Count > 0)
        {
            bodyPanel.Children.Add(new TextBlock
            {
                Text = string.Join("\n", failures.Take(10)) +
                       (failures.Count > 10 ? $"\n… and {failures.Count - 10} more" : ""),
                TextWrapping = TextWrapping.Wrap, FontSize = 12
            });
        }
        else
        {
            bodyPanel.Children.Add(new TextBlock
            {
                Text = $"All {issued} approved row{(issued == 1 ? "" : "s")} issued.",
                FontSize = 12
            });
        }
        dlgRes.SetBody(bodyPanel);
        dlgRes.AddButton("Open folder", onClick: () =>
        {
            try
            {
                var dir = AppSettings.SaveFolder;
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                { FileName = dir, UseShellExecute = true });
            }
            catch { }
            dlgRes.CloseWith();
        });
        if (failures.Count > 0)
        {
            dlgRes.AddButton($"Fix {failures.Count} card{(failures.Count == 1 ? "" : "s")}",
                onClick: () =>
                {
                    dlgRes.CloseWith();
                    if (_area == "batch" && ChkFilterAttention != null)
                        ChkFilterAttention.IsChecked = true;
                });
        }
        dlgRes.AddButton("Close", isDefault: true, isCancel: true);
        dlgRes.ShowDialog();
    }

    // ---- process photos stage (no approval, no issuing) ----

    /// <summary>
    /// Persists grid edits (dropdowns, text cells) immediately and re-validates
    /// the row so the Status column reflects the change. ComboBoxes in the grid
    /// update the row in-memory via TwoWay binding; this hook saves them.
    /// </summary>
    private void HookRow(BatchRow row)
    {
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "IsSelected") { UpdateBatchFooter(); return; }
            if (e.PropertyName is not ("Uid" or "Name" or "Blood" or "Position"
                or "Contract" or "PrintDateText" or "PhotoPath")) return;
            if (row.RowId == 0) return;   // not yet persisted — PersistBatchRow assigns RowId
            if (!BatchRowHasContent(row)) { row.Status = "Draft"; row.Error = ""; }
            else if (row.Status is "Draft" or "Failed" or "NeedsPhoto")
            {
                var err = ValidateBatchRow(row, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                row.Status = err == null ? "Draft" : "Failed";
                row.Error = err ?? "";
            }
            PersistBatchRow(row);
        };
    }

    private string? ValidateBatchRow(BatchRow row, HashSet<string> seenUids)
        // Re-issue and Replace-on-issue rows target an existing employee on
        // purpose — the uidExists guard only applies to new cards.
        => BatchValidator.Validate(
            new BatchRowData(row.Uid, row.Name, row.Blood, row.Position, row.Contract,
                row.PrintDateText, row.PhotoPath),
            seenUids,
            row.CardType is "Re-issue" or "Replace on issue"
                ? _ => false
                : uid => _svc.Store.FindEmployeeByUid(uid) != null);

    private async void StartBatch_Click(object sender, RoutedEventArgs e)
    {
        if (_batchRows.Count == 0)
        { IDForge.Dialogs.AppDialog.Info(this, "Batch", "No rows yet", "Add rows first."); return; }
        // validate everything up front; invalid rows are marked Failed w/ reason
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toProcess = new List<BatchRow>();
        foreach (var row in _batchRows)
        {
            if (!BatchRowHasContent(row)) continue;   // H-B: empty rows aren't work
            if (row.Status is "Issued" or "Skipped" or "NeedsReview" or "Processing") continue;
            var err = ValidateBatchRow(row, seen);
            if (err == null) { row.Status = "Draft"; toProcess.Add(row); }
            else { row.Status = "Failed"; row.Error = err; }
            PersistBatchRow(row);
        }
        DgBatch.Items.Refresh();
        var withPhoto = toProcess.Where(r => !string.IsNullOrWhiteSpace(r.PhotoPath)).ToList();
        if (withPhoto.Count == 0) { TxtBatchStatus.Text = "No rows with photos to process."; UpdateBatchSummary(); return; }

        _batchLog.Clear();
        _batchLog.Add($"Photo processing started {DateTime.Now:yyyy-MM-dd HH:mm:ss} — {withPhoto.Count} rows");
        _batchCts = new CancellationTokenSource();
        BtnPreparePhotos.IsEnabled = false;
        PnlStatusPhotos.Visibility = Visibility.Visible;
        TxtStatusPhotos.Text = $"Preparing photos: 0 of {withPhoto.Count}";
        TxtBatchStatus.Text = $"Preparing photos for {withPhoto.Count} row(s)...";
        try
        {
            await ProcessPhotosAsync(withPhoto, _batchCts.Token);
            _batchLog.Add($"Processing finished {DateTime.Now:HH:mm:ss}");
            TxtBatchStatus.Text = "Photos processed — open Review to check each card.";
        }
        catch (OperationCanceledException)
        {
            _batchLog.Add($"Processing cancelled {DateTime.Now:HH:mm:ss}");
            TxtBatchStatus.Text = "Processing cancelled.";
        }
        finally
        {
            BtnPreparePhotos.IsEnabled = true;
            PnlStatusPhotos.Visibility = Visibility.Collapsed;
            WriteBatchLog();
            UpdateBatchSummary();
        }
    }

    private async Task ProcessPhotosAsync(List<BatchRow> rows, CancellationToken ct)
    {
        int done = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            row.Status = "Processing";
            TxtStatusPhotos.Text = $"Preparing photos: {done} of {rows.Count}";
            DgBatch.Items.Refresh();
            try
            {
                var mode = row.BgMode switch { "Model" => BgMode.Model, "Keep" => BgMode.Keep, _ => BgMode.PlainWhite };
                var job = await Task.Run(() => _svc.ProcessPhoto(row.PhotoPath!, mode), ct);
                if (job.Cutout == null)
                {
                    row.Status = "Failed";
                    row.Error = job.Warning ?? "photo error";
                }
                else
                {
                    row.Cutout?.Dispose(); row.WindowImage?.Dispose();
                    row.Cutout = job.Cutout;
                    row.AutoTransform = job.AutoTransform;
                    row.BgMethod = job.BgMethod;
                    row.Warning = job.Warning;
                    if (job.AutoTransform != null)
                    {
                        row.AutoScale = job.AutoTransform.Scale;
                        row.AutoOffsetX = job.AutoTransform.OffsetX;
                        row.AutoOffsetY = job.AutoTransform.OffsetY;
                    }
                    row.Zoom = 1; row.OffsetX = 0; row.OffsetY = 0;
                    row.CutoutPath = _svc.CachePhoto(row.Cutout, $"B{row.RowId}");
                    row.WindowImage = job.WindowImage;
                    row.Status = "NeedsReview";
                    row.Error = "";
                }
                _batchLog.Add($"{DateTime.Now:HH:mm:ss} {row.Uid}: {row.Status} {row.Error}");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                row.Status = "Failed"; row.Error = ex.Message;
                _batchLog.Add($"{DateTime.Now:HH:mm:ss} {row.Uid}: Error {ex.Message}");
            }
            PersistBatchRow(row);
            done++;
            TxtStatusPhotos.Text = $"Preparing photos: {done} of {rows.Count}";
            DgBatch.Items.Refresh();
        }
    }

    private void BatchCancel_Click(object sender, RoutedEventArgs e) => _batchCts?.Cancel();

    private void BatchOpenOutput_Click(object sender, RoutedEventArgs e)
    {
        var dir = AppSettings.SaveFolder;   // H-C: issues write to the Settings folder
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        { FileName = dir, UseShellExecute = true });
    }

    private void WriteBatchLog()
    {
        try
        {
            var path = Path.Combine(AppPaths.DataDir,
                $"batch_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            File.WriteAllLines(path, _batchLog);
            TxtBatchLog.Text = $"Log: {path}";
        }
        catch { /* logging is best-effort */ }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _previewDebounce.Stop();
        _draftTimer.Stop();
        foreach (var r in _batchRows) { r.Cutout?.Dispose(); r.WindowImage?.Dispose(); }
        // Dispose under _photoLock AND null the fields: a preview/issue render
        // may be reading these bitmaps on a thread-pool thread — disposing
        // unlocked (or leaving disposed refs) crashes SkiaSharp.
        lock (_photoLock) { _cutout?.Dispose(); _windowImage?.Dispose(); _cutout = _windowImage = null; }
        _svc.Dispose();
        base.OnClosed(e);
    }
}
