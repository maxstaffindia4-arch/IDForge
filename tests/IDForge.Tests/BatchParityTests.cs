using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IDForge;
using IDForge.Core;
using IDForge.Core.Data;

namespace IDForge.Tests;

/// <summary>BATCH_VISUAL_PARITY_PLAN acceptance: header/progress layout at the
/// §2/§3 sizes, saved-batch behaviour, progress-card counts, window title,
/// and the committed header screenshots.</summary>
[Collection("Wpf")]
public class BatchParityTests
{
    private static MainWindow NewShownBatch(int w, int h)
    {
        var win = FixPassTests.NewWindow();
        win.Show();
        win.ShowArea("batch");
        win.MaxWidth = double.PositiveInfinity;
        win.MaxHeight = double.PositiveInfinity;
        win.Width = w; win.Height = h;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = 40; win.Top = 40;
        win.UpdateLayout();
        return win;
    }

    private static string ShotsDir() => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..",
        "docs", "redesign", "shots"));

    private static void SettleThenClose(MainWindow win)
    {
        for (int i = 0; i < 20; i++)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
        win.Close();
    }

    private static void SaveWindow(MainWindow win, string path)
    {
        var rtb = new RenderTargetBitmap(
            (int)Math.Ceiling(win.ActualWidth), (int)Math.Ceiling(win.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        rtb.Render(win);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) return t;
            var r = FindVisualChild<T>(c);
            if (r != null) return r;
        }
        return null;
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

    private static T Find<T>(Window win, string name) where T : FrameworkElement
        => (T)win.FindName(name)!;

    private static Rect OnScreenRect(FrameworkElement el, Window win)
    {
        // Client-area coordinates: TransformToAncestor(window) already yields
        // position relative to the window's top-left, so no screen offset.
        var r = el.TransformToAncestor(win).TransformBounds(
            new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        return r;
    }

    /// <summary>Adds a content row directly (bypasses the store) with a status.</summary>
    private static BatchRow AddRow(MainWindow win, string uid, string name, string status)
    {
        var row = new BatchRow { Uid = uid, Name = name, Status = status,
            Position = "JE", Contract = "Permanent",
            PrintDateText = "2026-12-01" };
        win.WatchBatchRow(row);
        win.BatchRows.Add(row);
        return row;
    }

    [Fact]
    public void BatchHeader_Elements_Inside_Window_At_All_Sizes()
    {
        WpfSta.Run(() =>
        {
            foreach (var (w, h) in new[] { (1280, 800), (1100, 700), (860, 620) })
            {
                var win = NewShownBatch(w, h);
                AddRow(win, "75000001", "Bounds Person", "NeedsReview");
                win.UpdateLayout();
                try
                {
                    foreach (var name in new[]
                    {
                        "TxtBatchName", "BtnRenameBatch", "TxtEmployeeCount",
                        "TxtSaved", "BtnBatches", "BtnNewBatch",
                        "TxtIssuedCount", "TxtRemaining", "GridProgress",
                        "PnlBatchLegend", "BtnReview", "TxtReviewReason"
                    })
                    {
                        var el = win.FindName(name) as FrameworkElement;
                        Assert.True(el != null, $"{name} missing at {w}x{h}");
                        Assert.True(el!.IsVisible, $"{name} not visible at {w}x{h}");
                        var r = OnScreenRect(el, win);
                        Assert.True(r.Width > 0 && r.Height > 0, $"{name} empty rect at {w}x{h}");
                        Assert.True(r.Right <= win.ActualWidth + 1 && r.Bottom <= win.ActualHeight + 1,
                            $"{name} outside window at {w}x{h}: {r}");
                    }
                }
                finally { SettleThenClose(win); }
            }
        });
    }

    [Fact]
    public void Batch_Progress_Card_Counts_And_Bar()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                // empty batch
                Assert.Equal("No rows yet", Find<TextBlock>(win, "TxtIssuedCount").Text);
                Assert.Equal("", Find<TextBlock>(win, "TxtRemaining").Text);

                AddRow(win, "71000001", "Issued One", "Issued");
                AddRow(win, "71000002", "Review Two", "NeedsReview");
                AddRow(win, "71000003", "Bad Three", "Failed");
                AddRow(win, "71000004", "Skip Four", "Skipped");
                win.BatchRows.Add(new BatchRow { Status = "Draft" });   // truly empty: not counted
                win.UpdateLayout();

                var counts = Find<TextBlock>(win, "TxtIssuedCount").Text;
                Assert.Equal("1 of 4 issued", counts);
                Assert.Equal("— 1 to review", Find<TextBlock>(win, "TxtRemaining").Text);
                Assert.Equal("4 employees", Find<TextBlock>(win, "TxtEmployeeCount").Text);

                // bar: issued=1, review=1, attention=1, processing=0
                var grid = Find<Grid>(win, "GridProgress");
                var cols = grid.ColumnDefinitions;
                Assert.Equal(new GridLength(1, GridUnitType.Star), cols[0].Width);
                Assert.Equal(new GridLength(1, GridUnitType.Star), cols[1].Width);
                Assert.Equal(new GridLength(1, GridUnitType.Star), cols[2].Width);
                Assert.Equal(new GridLength(0, GridUnitType.Star), cols[3].Width);

                // legend has 5 items
                var legend = Find<WrapPanel>(win, "PnlBatchLegend");
                Assert.Equal(5, legend.Children.Count);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Saved_Batches_Rename_New_And_Switch()
    {
        WpfSta.Run(() =>
        {
            MainWindow.BatchNamePrompt = (_, initial) => initial == "June starters" ? null : "June starters";
            var win = NewShownBatch(1280, 800);
            BatchSession? first = null;
            try
            {
                AddRow(win, "72000001", "Person One", "Draft");
                win.PersistBatchRow(win.BatchRows[0]);
                first = win.Svc.Store.LatestOpenSession();
                Assert.NotNull(first);

                // rename
                MainWindow.BatchNamePrompt = (_, _) => "June starters";
                ((Button)win.FindName("BtnRenameBatch")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal("June starters", win.Svc.Store.BatchSession(first!.Id)!.Name);
                Assert.Equal("June starters", Find<TextBlock>(win, "TxtBatchName").Text);
                Assert.Contains("Batch: June starters", win.Title);

                // new batch
                MainWindow.BatchNamePrompt = (_, _) => "July starters";
                ((Button)win.FindName("BtnNewBatch")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(0, win.BatchRows.Count);
                Assert.Equal("July starters", Find<TextBlock>(win, "TxtBatchName").Text);
                var second = win.Svc.Store.BatchSessions().First(s => s.Name == "July starters");
                Assert.NotEqual(first.Id, second.Id);

                // switch back via the dropdown path
                win.OpenBatchSession(first.Id);
                Assert.Single(win.BatchRows);
                Assert.Equal("June starters", Find<TextBlock>(win, "TxtBatchName").Text);

                // summaries carry row counts
                var summaries = win.Svc.Store.BatchSessionSummaries();
                Assert.Contains(summaries, s => s.Id == first.Id && s.RowCount == 1);
                Assert.Contains(summaries, s => s.Id == second.Id && s.RowCount == 0);
            }
            finally
            {
                MainWindow.BatchNamePrompt = null;
                try
                {
                    foreach (var s in win.Svc.Store.BatchSessions())
                    {
                        foreach (var e in win.Svc.Store.BatchRows(s.Id))
                            win.Svc.Store.DeleteBatchRow(e.Id);
                        win.Svc.Store.CompleteBatchSession(s.Id);
                    }
                }
                catch { }
                SettleThenClose(win);
            }
        });
    }

    [Fact]
    public void Batch_Saved_Indicator_Updates_On_Persist()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            BatchSession? sess = null;
            try
            {
                var saved = Find<TextBlock>(win, "TxtSaved").Text;
                AddRow(win, "73000001", "Timed Row", "Draft");
                win.PersistBatchRow(win.BatchRows[0]);
                var after = Find<TextBlock>(win, "TxtSaved").Text;
                Assert.Matches(@"^Saved \d{2}:\d{2}$", after);
                sess = win.Svc.Store.LatestOpenSession();
            }
            finally
            {
                try
                {
                    var s = sess ?? win.Svc.Store.LatestOpenSession();
                    if (s != null)
                    {
                        foreach (var e in win.Svc.Store.BatchRows(s.Id))
                            win.Svc.Store.DeleteBatchRow(e.Id);
                        win.Svc.Store.CompleteBatchSession(s.Id);
                    }
                }
                catch { }
                SettleThenClose(win);
            }
        });
    }

    [Fact]
    public void Batch_Window_Title_Shows_Batch_Name()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                // unnamed batch: no doubled word
                Assert.DoesNotContain("Batch: Batch", win.Title);
                AddRow(win, "74000001", "Title Person", "Draft");
                win.PersistBatchRow(win.BatchRows[0]);
                Assert.Contains("Batch:", win.Title);
                Assert.DoesNotContain("Batch: Batch", win.Title);
                win.ShowArea("newcard");
                Assert.DoesNotContain("Batch:", win.Title);
                win.ShowArea("batch");
                Assert.Contains("Batch:", win.Title);
                Assert.DoesNotContain("Batch: Batch", win.Title);
            }
            finally { SettleThenClose(win); }
        });
    }

    // ---------- Part B: toolbar + filter chips (§2.3-2.4) ----------

    [Fact]
    public void Batch_Toolbar_And_Chips_Inside_Window_At_All_Sizes()
    {
        WpfSta.Run(() =>
        {
            foreach (var (w, h) in new[] { (1280, 800), (1100, 700), (860, 620) })
            {
                var win = NewShownBatch(w, h);
                AddRow(win, "76000001", "Toolbar Person", "NeedsReview");
                win.UpdateLayout();
                try
                {
                    foreach (var name in new[]
                    {
                        "PnlBatchToolbar", "PnlBatchButtons", "TxtBatchSearch",
                        "PnlBatchChips", "ChkFilterAll", "ChkFilterAttention",
                        "ChkFilterReview", "ChkFilterIssued", "ChkFilterReissue",
                        "BtnAddRow", "BtnDupRow", "BtnPasteRows", "BtnImportCsv",
                        "BtnExportCsv", "BtnPreparePhotos", "BtnRemoveSelected"
                    })
                    {
                        var el = win.FindName(name) as FrameworkElement;
                        Assert.True(el != null, $"{name} missing at {w}x{h}");
                        Assert.True(el!.IsVisible, $"{name} not visible at {w}x{h}");
                        var r = OnScreenRect(el, win);
                        Assert.True(r.Width > 0 && r.Height > 0, $"{name} empty rect at {w}x{h}");
                        Assert.True(r.Right <= win.ActualWidth + 1 && r.Bottom <= win.ActualHeight + 1,
                            $"{name} outside window at {w}x{h}: {r}");
                    }
                    // no toolbar button text clipped: the inner TextBlock must fit
                    // inside the button's content box (width - padding - border)
                    foreach (var name in new[] { "BtnAddRow", "BtnDupRow", "BtnPasteRows",
                        "BtnImportCsv", "BtnExportCsv", "BtnPreparePhotos", "BtnRemoveSelected" })
                    {
                        var b = (Button)win.FindName(name)!;
                        var tb = VisualDescendants(b).OfType<TextBlock>().FirstOrDefault();
                        Assert.True(tb != null, $"{name} has no text at {w}x{h}");
                        var avail = b.ActualWidth - 26; // ToolButton padding 12+12 + border 1+1
                        Assert.True(tb!.DesiredSize.Width <= avail + 0.5,
                            $"{name} text clipped at {w}x{h}: text={tb.DesiredSize.Width} avail={avail}");
                    }
                }
                finally { SettleThenClose(win); }
            }
        });
    }

    [Fact]
    public void Batch_Chips_Counts_Match_Grid()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                AddRow(win, "77000001", "One", "Issued");
                AddRow(win, "77000002", "Two", "NeedsReview");
                AddRow(win, "77000003", "Three", "Failed");
                AddRow(win, "77000004", "Four", "NeedsPhoto");
                win.BatchRows[3].PhotoPath = null;
                win.UpdateLayout();

                Assert.Equal("All 4", (string)Find<RadioButton>(win, "ChkFilterAll").Content);
                Assert.Equal("Needs attention 2", (string)Find<RadioButton>(win, "ChkFilterAttention").Content);
                Assert.Equal("Ready to review 1", (string)Find<RadioButton>(win, "ChkFilterReview").Content);
                Assert.Equal("Issued 1", (string)Find<RadioButton>(win, "ChkFilterIssued").Content);

                // attention chip shows Failed + NeedsPhoto rows
                var att = Find<RadioButton>(win, "ChkFilterAttention");
                att.IsChecked = true;
                win.UpdateLayout();
                var view = System.Windows.Data.CollectionViewSource.GetDefaultView(win.BatchRows);
                Assert.Equal(2, view.Cast<BatchRow>().Count());
                Assert.Equal("Showing 2 of 4", Find<TextBlock>(win, "TxtBatchShowing").Text);

                // issued chip
                Find<RadioButton>(win, "ChkFilterIssued").IsChecked = true;
                win.UpdateLayout();
                Assert.Single(view.Cast<BatchRow>().ToList());
                Assert.Equal("Showing 1 of 4", Find<TextBlock>(win, "TxtBatchShowing").Text);

                // back to All: no "Showing" unless selection exists
                Find<RadioButton>(win, "ChkFilterAll").IsChecked = true;
                win.UpdateLayout();
                Assert.Equal("", Find<TextBlock>(win, "TxtBatchShowing").Text);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Search_Filters_Grid_And_CtrlF()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                AddRow(win, "78000001", "Rahim Uddin", "NeedsReview");
                AddRow(win, "78000002", "Karim Ahmed", "NeedsReview");
                win.UpdateLayout();

                var search = Find<TextBox>(win, "TxtBatchSearch");
                search.Text = "rahim";
                win.UpdateLayout();
                var view = System.Windows.Data.CollectionViewSource.GetDefaultView(win.BatchRows);
                Assert.Single(view.Cast<BatchRow>().ToList());
                Assert.Equal("Showing 1 of 2", Find<TextBlock>(win, "TxtBatchShowing").Text);

                // Ctrl+F focuses the search box
                Assert.True(win.TryHandleShortcut(System.Windows.Input.Key.F,
                    System.Windows.Input.ModifierKeys.Control));
                Assert.True(search.IsKeyboardFocusWithin || search.IsFocused
                    || System.Windows.Input.Keyboard.FocusedElement == search);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Toolbar_Shortcuts_Add_Dup_Paste()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var before = win.BatchRows.Count;
                Assert.True(win.TryHandleShortcut(System.Windows.Input.Key.N,
                    System.Windows.Input.ModifierKeys.Control));
                Assert.Equal(before + 1, win.BatchRows.Count);

                var dg = Find<DataGrid>(win, "DgBatch");
                dg.SelectedItem = win.BatchRows[^1];
                Assert.True(win.TryHandleShortcut(System.Windows.Input.Key.D,
                    System.Windows.Input.ModifierKeys.Control));
                Assert.Equal(before + 2, win.BatchRows.Count);

                // Ctrl+V pastes rows — drive the clipboard seam directly since
                // the OS clipboard can be locked by other apps.
                MainWindow.ClipboardTextOverride = () => "Paste Name,JE,77000099,O+,Permanent,01/12/2026";
                try
                {
                    Assert.True(win.TryHandleShortcut(System.Windows.Input.Key.V,
                        System.Windows.Input.ModifierKeys.Control));
                    Assert.Equal(before + 3, win.BatchRows.Count);
                }
                finally { MainWindow.ClipboardTextOverride = null; }
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Toolbar_And_Filter_Screenshots()
    {
        WpfSta.Run(() =>
        {
            Directory.CreateDirectory(ShotsDir());
            var win = NewShownBatch(1280, 800);
            BatchSession? sess = null;
            try
            {
                AddRow(win, "79000001", "Aisha Rahman", "Issued");
                AddRow(win, "79000002", "Karim Uddin", "NeedsReview");
                AddRow(win, "79000003", "Fatema Khan", "Failed");
                AddRow(win, "79000004", "Hasan Ali", "NeedsPhoto");
                win.BatchRows[3].Error = "photo missing";
                win.UpdateLayout();
                SaveWindow(win, Path.Combine(ShotsDir(), "batch-toolbar-1280x800.png"));
            }
            finally { SettleThenClose(win); }

            var win2 = NewShownBatch(1280, 800);
            try
            {
                AddRow(win2, "79000011", "Nusrat Jahan", "Failed");
                AddRow(win2, "79000012", "Tanvir Hasan", "NeedsPhoto");
                AddRow(win2, "79000013", "Mim Akter", "NeedsReview");
                win2.BatchRows[0].Error = "bad uid";
                win2.BatchRows[1].Error = "photo missing";
                Find<RadioButton>(win2, "ChkFilterAttention").IsChecked = true;
                win2.UpdateLayout();
                SaveWindow(win2, Path.Combine(ShotsDir(), "batch-filter-attention-1280x800.png"));
            }
            finally { SettleThenClose(win2); }
        });
    }

    // ---------- Part C: grid, thumbnails, pills, selected row (§2.5-2.8) ----------

    [Fact]
    public void Batch_Grid_Columns_Order_Matches_Plan()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var dg = Find<DataGrid>(win, "DgBatch");
                var headers = dg.Columns.Select(c => c.Header?.ToString()).ToArray();
                Assert.IsType<CheckBox>(dg.Columns[0].Header);   // select-all checkbox
                Assert.Equal(new[] { "#", "Employee", "Employee ID", "Blood group",
                    "Position", "Contract", "Print date", "Card type", "Status", "Message" },
                    headers.Skip(1).ToArray());
                // no Photo column, no plain-text Status column (§2.6/D3)
                Assert.DoesNotContain("Photo", headers);
                Assert.True(dg.MinWidth >= 480 && dg.MinWidth <= 560,
                    $"DgBatch MinWidth={dg.MinWidth} must let the grid fit narrow windows; " +
                    "column overflow scrolls inside the grid");
                Assert.Equal(44, dg.MinRowHeight);
                Assert.Equal(ScrollBarVisibility.Auto,
                    dg.GetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty));
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Status_Pills_Per_State()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var expected = new Dictionary<string, (string label, string icon, bool spin)>
                {
                    ["Issued"] = ("Issued", "\uF00C", false),
                    ["NeedsReview"] = ("Ready to review", "\uF06E", false),
                    ["Failed"] = ("Needs attention", "\uF06A", false),
                    ["NeedsPhoto"] = ("Needs photo", "\uF06A", false),
                    ["Processing"] = ("Processing", "\uF110", true),
                    ["Approved"] = ("Issuing…", "\uF110", true),
                    ["Skipped"] = ("Skipped", "\uF056", false),
                    ["Draft"] = ("Draft", "\uF15B", false),
                };
                foreach (var (status, (label, icon, spin)) in expected)
                {
                    var row = new BatchRow { Uid = "88000001", Name = "P", Status = status };
                    Assert.Equal(label, row.StatusPillLabel);
                    Assert.Equal(icon, row.StatusPillIcon);
                    Assert.Equal(spin, row.StatusPillSpinning);
                    Assert.NotNull(row.StatusPillBg);
                    Assert.NotNull(row.StatusPillFg);
                }
                // card-type pills
                var re = new BatchRow { CardType = "Re-issue" };
                Assert.True(re.CardTypeIsReissue);
                Assert.Equal("\uF2F1", re.CardTypePillIcon);
                var fresh = new BatchRow();
                Assert.False(fresh.CardTypeIsReissue);
                Assert.Equal("\uF067", fresh.CardTypePillIcon);
            }
            finally { SettleThenClose(win); }
        });
    }

    /// <summary>Regression: the status-pill RotateTransform lives in a DataTemplate
    /// and is frozen; SpinBatchIcons must swap in an unfrozen instance instead of
    /// throwing "Cannot modify frozen object".</summary>
    [Fact]
    public void Batch_Spinner_Replaces_Frozen_Template_Transform()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var row = AddRow(win, "88000002", "Spinner", "Processing");
                win.UpdateLayout();
                var dg = Find<DataGrid>(win, "DgBatch");
                dg.ScrollIntoView(row);
                win.UpdateLayout();

                TextBlock? spinner = null;
                var drow = dg.ItemContainerGenerator.ContainerFromItem(row) as DataGridRow;
                Assert.NotNull(drow);
                spinner = VisualDescendants(drow!).OfType<TextBlock>()
                    .FirstOrDefault(t => (t.Tag as string) == "BatchSpinner");
                Assert.NotNull(spinner);
                var before = (spinner!.RenderTransform as RotateTransform)?.Angle ?? -1;

                win.SpinBatchIcons();
                win.SpinBatchIcons();

                var rt = spinner.RenderTransform as RotateTransform;
                Assert.NotNull(rt);
                Assert.False(rt!.IsFrozen);
                Assert.True(rt.Angle != before && rt.Angle != 0,
                    $"spinning row should advance the angle, got {rt.Angle} (was {before})");

                // non-spinning rows reset to 0 without throwing
                row.Status = "Issued";
                win.SpinBatchIcons();
                Assert.Equal(0, ((spinner.RenderTransform as RotateTransform)?.Angle) ?? -1);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Uid_Invalid_Red_Border_And_Message()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var row = AddRow(win, "12", "Short ID", "Draft");   // 2 digits -> invalid
                win.UpdateLayout();
                Assert.True(row.UidInvalid);
                var brush = Assert.IsType<SolidColorBrush>(row.UidInvalidBrush);
                Assert.Equal(Color.FromRgb(0xEF, 0x44, 0x44), brush.Color);
                Assert.True(row.MessageIsError);
                Assert.Contains("letters and digits", row.Message);

                // valid uid clears it
                row.Uid = "88000002";
                win.UpdateLayout();
                Assert.False(row.UidInvalid);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Photo_Placeholder_And_Thumbnail()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            string? png = null;
            try
            {
                // real tiny PNG for the thumbnail path
                using (var bmp = new SkiaSharp.SKBitmap(40, 48))
                {
                    bmp.Erase(SkiaSharp.SKColors.SteelBlue);
                    using var img = SkiaSharp.SKImage.FromBitmap(bmp);
                    using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
                    png = Path.Combine(Path.GetTempPath(), $"batchthumb_{Guid.NewGuid():N}.png");
                    using (var fs = File.Create(png)) data.SaveTo(fs);
                }

                var needsPhoto = AddRow(win, "89000001", "Needs Photo", "NeedsPhoto");
                var draft = AddRow(win, "89000002", "", "Draft");
                var issued = AddRow(win, "89000003", "Issued Row", "Issued");
                var withPhoto = AddRow(win, "89000004", "Has Photo", "Draft");
                withPhoto.PhotoPath = png;
                win.UpdateBatchSummary();
                win.UpdateLayout();

                Assert.Equal(1, needsPhoto.PhotoPlaceholderKind);
                Assert.True(needsPhoto.ShowPhotoPlaceholderRed);
                Assert.True(needsPhoto.ShowAddPhotoLink);

                Assert.Equal(2, draft.PhotoPlaceholderKind);
                Assert.True(draft.ShowPhotoPlaceholderGrey);

                Assert.Equal(0, issued.PhotoPlaceholderKind);
                Assert.False(issued.ShowPhotoPlaceholderRed || issued.ShowPhotoPlaceholderGrey);

                Assert.True(withPhoto.ShowThumb);
                Assert.NotNull(withPhoto.Thumb);
                Assert.Equal(0, withPhoto.PhotoPlaceholderKind);
            }
            finally
            {
                SettleThenClose(win);
                if (png != null) try { File.Delete(png); } catch { }
            }
        });
    }

    [Fact]
    public void Batch_Selection_Checkbox_Syncs_Grid()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                AddRow(win, "90000001", "One", "Draft");
                AddRow(win, "90000002", "Two", "Draft");
                var dg = Find<DataGrid>(win, "DgBatch");
                win.UpdateLayout();

                // Grid selection moves the "current" row only — it must not
                // check/uncheck the Select boxes (multi-select is checkbox-driven).
                dg.SelectedItem = win.BatchRows[0];
                Assert.Same(win.BatchRows[0], dg.SelectedItem);
                Assert.False(win.BatchRows[0].IsSelected);
                Assert.False(win.BatchRows[1].IsSelected);
                Assert.Equal("", Find<TextBlock>(win, "TxtBatchShowing").Text);

                // checking boxes accumulates selection independently of the grid
                win.BatchRows[0].IsSelected = true;
                win.BatchRows[1].IsSelected = true;
                Assert.Equal("2 selected", Find<TextBlock>(win, "TxtBatchShowing").Text);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Reissue_Message_Shows_Previous_And_New_Dates()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var emp = new Employee
                {
                    Uid = "91000001", Name = "Re Issue Person", BloodGroup = "O+",
                    Position = "Nurse", ContractType = "Permanent"
                };
                var empId = win.Svc.Store.InsertEmployee(emp);
                var issueDate = new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero);
                win.Svc.Store.InsertIssue(new CardIssue
                {
                    EmployeeId = empId, Version = 1,
                    PrintDate = new DateOnly(2026, 3, 10),
                    ValidUntil = new DateOnly(2027, 3, 10), IssuedAt = issueDate
                });

                var row = AddRow(win, "91000001", "Re Issue Person", "NeedsReview");
                row.PrintDateText = "2026-12-01";
                row.Contract = "Contractual";
                // existing UID is a conflict until the operator picks Use saved
                row.UidConflictChoice = "saved";
                row.UidConflictChoiceForUid = "91000001";
                win.UpdateBatchSummary();

                Assert.Equal("Re-issue", row.CardType);
                var expected = $"Replaces card issued 10/03/2026. New validity until " +
                    $"{Validity.CalculateValidUntil(row.PrintDate, row.Contract):dd/MM/yyyy}.";
                Assert.Equal(expected, row.ReplacesText);
                Assert.Contains(row.ReplacesText, row.Message);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Grid_Screenshots()
    {
        WpfSta.Run(() =>
        {
            Directory.CreateDirectory(ShotsDir());
            string? png = null;
            try
            {
                using (var bmp = new SkiaSharp.SKBitmap(60, 72))
                {
                    bmp.Erase(SkiaSharp.SKColors.SeaGreen);
                    using var img = SkiaSharp.SKImage.FromBitmap(bmp);
                    using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
                    png = Path.Combine(Path.GetTempPath(), $"batchgrid_{Guid.NewGuid():N}.png");
                    using (var fs = File.Create(png)) data.SaveTo(fs);
                }

                var win = NewShownBatch(1280, 800);
                try
                {
                    var r1 = AddRow(win, "92000001", "Aisha Rahman", "Issued");
                    var r2 = AddRow(win, "92000002", "Karim Uddin", "NeedsReview");
                    var r3 = AddRow(win, "92000003", "Fatema Khan", "Failed");
                    r3.Error = "bad uid";
                    var r4 = AddRow(win, "92000004", "Hasan Ali", "NeedsPhoto");
                    r4.Error = "photo missing";
                    var r5 = AddRow(win, "92000005", "Nusrat Jahan", "Draft");
                    r5.PhotoPath = png;
                    var r6 = AddRow(win, "92000006", "Tanvir Hasan", "Skipped");
                    win.UpdateBatchSummary();
                    win.UpdateLayout();
                    SaveWindow(win, Path.Combine(ShotsDir(), "batch-grid-1280x800.png"));
                }
                finally { SettleThenClose(win); }

                var win2 = NewShownBatch(1100, 700);
                try
                {
                    for (int i = 0; i < 8; i++)
                        AddRow(win2, $"9300000{i}", $"Person Number {i + 1}",
                            i % 3 == 0 ? "NeedsReview" : i % 3 == 1 ? "Draft" : "Issued");
                    win2.UpdateBatchSummary();
                    win2.UpdateLayout();
                    SaveWindow(win2, Path.Combine(ShotsDir(), "batch-grid-1100x700.png"));
                }
                finally { SettleThenClose(win2); }
            }
            finally
            {
                if (png != null) try { File.Delete(png); } catch { }
            }
        });
    }

    [Fact]
    public void Batch_Header_Screenshots()
    {
        WpfSta.Run(() =>
        {
            Directory.CreateDirectory(ShotsDir());
            var win = NewShownBatch(1280, 800);
            BatchSession? sess = null;
            try
            {
                AddRow(win, "74000001", "Aisha Rahman", "Issued");
                AddRow(win, "74000002", "Karim Uddin", "NeedsReview");
                AddRow(win, "74000003", "Fatema Khan", "Failed");
                AddRow(win, "74000004", "Hasan Ali", "Processing");
                AddRow(win, "74000005", "", "Draft");
                win.UpdateLayout();
                SaveWindow(win, Path.Combine(ShotsDir(), "batch-header-1280x800.png"));
            }
            finally { SettleThenClose(win); }

            var win2 = NewShownBatch(860, 620);
            try
            {
                win2.BatchRows.Add(new BatchRow { Uid = "74000011", Name = "Nusrat Jahan", Status = "NeedsReview" });
                win2.UpdateLayout();
                SaveWindow(win2, Path.Combine(ShotsDir(), "batch-header-860x620.png"));
            }
            finally { SettleThenClose(win2); }
        });
    }

    [Fact]
    public void Batch_Footer_StatusBar_And_Responsive()
    {
        WpfSta.Run(() =>
        {
            // 860x620: footer inside window, progress card stacks review below counts,
            // status-bar photo progress hidden, footer shot saved.
            var win = NewShownBatch(860, 620);
            try
            {
                AddRow(win, "75000011", "Nusrat Jahan", "NeedsReview");
                AddRow(win, "75000012", "Tanvir Hasan", "Failed");
                win.UpdateBatchSummary();
                win.UpdateLayout();

                foreach (var name in new[] { "TxtBatchShowing", "PnlStatusPhotos" })
                {
                    var el = win.FindName(name) as FrameworkElement;
                    Assert.True(el != null, $"{name} missing");
                }

                // Stacked progress card: review panel sits below the counts block.
                var review = win.FindName("PnlBatchReview") as FrameworkElement;
                var counts = win.FindName("PnlCountsBlock") as FrameworkElement;
                Assert.True(review != null && counts != null, "progress card panels missing");
                var rReview = OnScreenRect(review!, win);
                var rCounts = OnScreenRect(counts!, win);
                Assert.True(rReview.Top >= rCounts.Bottom - 1,
                    $"review should stack below counts at 860: {rReview} vs {rCounts}");

                // Footer: no showing text until a filter/search is active.
                var showing = win.FindName("TxtBatchShowing") as TextBlock;
                Assert.Equal("", showing!.Text);
                var chip = win.FindName("ChkFilterAttention") as RadioButton;
                chip!.IsChecked = true;
                win.UpdateLayout();
                Assert.Contains("Showing 1 of 2", showing.Text);
                Assert.Contains("Needs attention", chip.Content!.ToString());

                (win.FindName("ChkFilterAll") as RadioButton)!.IsChecked = true;
                win.UpdateLayout();
                Assert.Equal("", showing.Text);
                Directory.CreateDirectory(ShotsDir());
                SaveWindow(win, Path.Combine(ShotsDir(), "batch-footer-860x620.png"));
            }
            finally { SettleThenClose(win); }

            // 1280x800: progress card side-by-side (review right of counts).
            var win2 = NewShownBatch(1280, 800);
            try
            {
                AddRow(win2, "75000021", "Aisha Rahman", "NeedsReview");
                win2.UpdateBatchSummary();
                win2.UpdateLayout();
                var review2 = win2.FindName("PnlBatchReview") as FrameworkElement;
                var counts2 = win2.FindName("PnlCountsBlock") as FrameworkElement;
                var rR = OnScreenRect(review2!, win2);
                var rC = OnScreenRect(counts2!, win2);
                Assert.True(rR.Left > rC.Left || rR.Top < rC.Top,
                    "progress card should be side-by-side at 1280");
                Assert.True(rR.Top <= rC.Bottom, "review should overlap counts row at 1280");
            }
            finally { SettleThenClose(win2); }

            // Status-bar photo progress appears only while preparing.
            var win3 = NewShownBatch(1280, 800);
            try
            {
                var pnl = win3.FindName("PnlStatusPhotos") as FrameworkElement;
                var spinner = win3.FindName("TxtStatusSpinner") as FrameworkElement;
                var txt = win3.FindName("TxtStatusPhotos") as TextBlock;
                Assert.True(pnl != null && txt != null && spinner != null, "status photo controls missing");
                Assert.Equal(Visibility.Collapsed, pnl!.Visibility);
            }
            finally { SettleThenClose(win3); }
        });
    }

    // ---------------- Part E: behaviour ----------------

    [Fact]
    public void Batch_Paste_Order_Name_Position_Uid_Blood_Contract_Date_Photo()
    {
        // Decision 7: Name, Position, Employee ID, Blood group, Contract,
        // Print date; CSV photo column after.
        var rows = MainWindow.ParseRows(
            "Aisha Rahman,JE,77000099,O+,Permanent,01/12/2026,C:\\photos\\a.png\n" +
            "Karim Uddin,Manager,77000098,A+,Contractual,2026-12-01,");
        Assert.Equal(2, rows.Count);
        var r = rows[0];
        Assert.Equal("Aisha Rahman", r.Name);
        Assert.Equal("JE", r.Position);
        Assert.Equal("77000099", r.Uid);
        Assert.Equal("O+", r.Blood);
        Assert.Equal("Permanent", r.Contract);
        Assert.Equal("01/12/2026", r.PrintDateText);
        Assert.Equal("C:\\photos\\a.png", r.PhotoPath);
        Assert.Equal("", rows[1].PhotoPath ?? "");
    }

    [Fact]
    public void Batch_Issue_Only_From_Header_And_Review()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            ReviewWindow? review = null;
            try
            {
                AddRow(win, "76000001", "Issue Path", "NeedsReview");
                win.UpdateBatchSummary();
                // No issue control inside the grid or the footer.
                foreach (var b in VisualDescendants(Find<DataGrid>(win, "DgBatch")).OfType<Button>())
                    Assert.DoesNotContain("Issue", b.Content?.ToString() ?? "");
                // Review exposes exactly the two issue actions (override 5).
                review = new ReviewWindow(win, win.BatchRows);
                Assert.NotNull(review.FindName("BtnIssueThis"));
                Assert.NotNull(review.FindName("BtnApproveNext"));
            }
            finally { review?.Close(); SettleThenClose(win); }
        });
    }

    [Fact]
    public async System.Threading.Tasks.Task Batch_Issue_Batch_Gate_And_Transaction()
    {
        await WpfSta.RunAsync(async () =>
        {
            var win = NewShownBatch(1280, 800);
            string? confirmHeading = null; int confirmCalls = 0;
            string? resultHeading = null; string? resultBody = null;
            MainWindow.BatchIssueConfirmOverride = (_, _, heading, _, _) =>
            { confirmCalls++; confirmHeading = heading; return true; };
            MainWindow.BatchIssueResultOverride = (h, b) => { resultHeading = h; resultBody = b; };
            try
            {
                var a = AddRow(win, "76000011", "Approve One", "NeedsReview");
                a.Position = "Manager"; a.Blood = "O+";   // valid fields; only the photo is missing
                var b = AddRow(win, "76000012", "Skip Two", "NeedsReview");
                AddRow(win, "76000013", "Done Three", "Issued");
                win.UpdateBatchSummary();

                // Locked: two rows need a decision, hint explains.
                Assert.False(win.FindName("BtnIssueBatch") is Button { IsEnabled: true });
                var btn = (Button)win.FindName("BtnIssueBatch")!;
                Assert.False(btn.IsEnabled);
                Assert.Equal("Approve or skip 2 more to unlock",
                    ((TextBlock)win.FindName("TxtIssueBatchHint")!).Text);
                Assert.Equal("0", ((TextBlock)win.FindName("TxtIssueBatchN")!).Text);

                // Approve one, skip one -> unlocked with count 1.
                a.Approved = true;
                b.Status = "Skipped";
                win.UpdateBatchSummary();
                Assert.True(btn.IsEnabled);
                Assert.Equal("1", ((TextBlock)win.FindName("TxtIssueBatchN")!).Text);
                Assert.Equal("", ((TextBlock)win.FindName("TxtIssueBatchHint")!).Text);
                Assert.Single(win.IssueBatchTargets());
                Assert.Equal(0, win.IssueBatchPendingCount());

                // Issue path runs once confirmed; row has no processed photo so
                // it fails validation and lands as Failed — nothing issued.
                await win.IssueApprovedRowsAsync();
                Assert.Equal(1, confirmCalls);
                Assert.Contains("Issue 1 card", confirmHeading);
                Assert.Equal("Failed", a.Status);
                Assert.Contains("photo", a.Error);
                Assert.Equal(0, a.AttemptCount);
                Assert.NotNull(resultHeading);
                Assert.Contains("Issued 0 of 1", resultBody);

                // Declined confirm -> nothing happens at all.
                a.Status = "NeedsReview"; a.Error = ""; a.AttemptCount = 0;
                win.UpdateBatchSummary();
                MainWindow.BatchIssueConfirmOverride = (_, _, _, _, _) => false;
                await win.IssueApprovedRowsAsync();
                Assert.Equal("NeedsReview", a.Status);
            }
            finally
            {
                MainWindow.BatchIssueConfirmOverride = null;
                MainWindow.BatchIssueResultOverride = null;
                SettleThenClose(win);
            }
        });
    }

    /// <summary>FIX 6: the lock hint always reads "Approve or skip N more to
    /// unlock"; N counts content rows that are neither approved nor skipped.
    /// Empty rows never count.</summary>
    [Fact]
    public void Batch_Issue_Hint_Wording_N0_N1_N3()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            var hint = () => ((TextBlock)win.FindName("TxtIssueBatchHint")!).Text;
            try
            {
                // N=0: a single EMPTY row — no content, so nothing to decide.
                win.BatchRows.Add(new BatchRow());
                win.UpdateBatchSummary();
                Assert.False(((Button)win.FindName("BtnIssueBatch")!).IsEnabled);
                Assert.Equal("Approve or skip 0 more to unlock", hint());

                // N=1: one content row awaiting a decision.
                var r1 = AddRow(win, "77000001", "Hint One", "NeedsReview");
                win.UpdateBatchSummary();
                Assert.Equal("Approve or skip 1 more to unlock", hint());

                // N=3: three undecided content rows.
                AddRow(win, "77000002", "Hint Two", "NeedsReview");
                AddRow(win, "77000003", "Hint Three", "Draft");
                win.UpdateBatchSummary();
                Assert.Equal("Approve or skip 3 more to unlock", hint());

                // Approved/skipped/issued rows drop out of N.
                r1.Approved = true;
                win.BatchRows.Last().Status = "Skipped";
                win.UpdateBatchSummary();
                Assert.Equal("Approve or skip 1 more to unlock", hint());
            }
            finally { SettleThenClose(win); }
        });
    }

    /// <summary>Tooltip fix: the Issue batch tooltip is never an empty
    /// string — enabled shows what it does, disabled shows the lock reason.
    /// The grid Message cell tooltip is null (no tooltip) when empty.</summary>
    [Fact]
    public void Batch_Issue_Tooltip_Never_Empty_And_Message_Tooltip_Null_When_Blank()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var btn = (Button)win.FindName("BtnIssueBatch")!;

                // Disabled, nothing to decide: non-empty reason, not "".
                win.BatchRows.Add(new BatchRow());
                win.UpdateBatchSummary();
                Assert.False(btn.IsEnabled);
                Assert.False(string.IsNullOrWhiteSpace(btn.ToolTip as string));

                // Disabled, one undecided row: the plan's lock reason.
                var r1 = AddRow(win, "77000011", "Tip Person", "NeedsReview");
                win.UpdateBatchSummary();
                Assert.Equal("Approve or skip 1 more to unlock", btn.ToolTip);

                // Enabled: describes the action, still never empty.
                r1.Approved = true;
                win.UpdateBatchSummary();
                Assert.True(btn.IsEnabled);
                var tip = btn.ToolTip as string;
                Assert.False(string.IsNullOrWhiteSpace(tip));
                Assert.Contains("Issue the 1 approved card", tip);
                Assert.Contains("Ctrl+Shift+I", tip);

                // Message cell: empty message -> null tooltip (no blank box);
                // a real message -> that message.
                Assert.Null(r1.MessageToolTip);
                r1.Message = "Duplicate UID";
                Assert.Equal("Duplicate UID", r1.MessageToolTip);
            }
            finally { SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Filter_Chips_Have_Labels_And_Counts_On_Empty_Batch()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                // Empty batch, no rows ever added: chips must still show their
                // labels and counts — never render as bare grey circles.
                foreach (var (name, label) in new (string, string)[]
                {
                    ("ChkFilterAll", "All"), ("ChkFilterAttention", "Needs attention"),
                    ("ChkFilterReview", "Ready to review"), ("ChkFilterIssued", "Issued"),
                    ("ChkFilterReissue", "Re-issues")
                })
                {
                    var chip = Find<RadioButton>(win, name);
                    var text = chip.Content?.ToString() ?? "";
                    Assert.Contains(label, text);
                    Assert.Matches(@"\d+$", text);   // live count appended
                    var r = OnScreenRect(chip, win);
                    Assert.True(r.Width > 40 && r.Height > 16,
                        $"{name} collapsed to a circle: {r}");
                }
            }
            finally { SettleThenClose(win); }
        });
    }

    /// <summary>FIX 3: every header, placeholder, cell value and pill must fit
    /// its column — measured as rendered text width vs column ActualWidth.</summary>
    [Fact]
    public void Batch_Grid_Text_Fits_Columns_At_1280_And_1100()
    {
        WpfSta.Run(() =>
        {
            foreach (var (w, h) in new[] { (1280, 800), (1100, 700) })
            {
                var win = NewShownBatch(w, h);
                var row = AddRow(win, "75000032", "Fit Person", "NeedsReview");
                win.UpdateLayout();
                try
                {
                    var dg = Find<DataGrid>(win, "DgBatch");
                    var failures = new List<string>();

                    // Headers: desired text width + 16 px header padding <= column width.
                    var headers = VisualDescendants(dg).OfType<DataGridColumnHeader>().ToList();
                    foreach (var col in dg.Columns)
                    {
                        var hd = headers.FirstOrDefault(x => Equals(x.Column, col));
                        if (hd == null) continue;
                        var tb = VisualDescendants(hd).OfType<TextBlock>().FirstOrDefault();
                        if (tb == null || string.IsNullOrEmpty(col.Header?.ToString())) continue;
                        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        if (tb.DesiredSize.Width + 16 > col.ActualWidth + 0.5)
                            failures.Add($"{w}px header '{col.Header}' needs {tb.DesiredSize.Width + 16:F0} > {col.ActualWidth:F0}");
                    }

                    var drow = dg.ItemContainerGenerator.ContainerFromIndex(0) as DataGridRow;
                    Assert.NotNull(drow);
                    foreach (var cell in VisualDescendants(drow!).OfType<DataGridCell>())
                    {
                        var inner = cell.ActualWidth - 8;   // BatchCell Padding 4,0
                        foreach (var tb in VisualDescendants(cell).OfType<TextBlock>()
                                     .Where(t => t.Visibility == Visibility.Visible && t.Text.Length > 0))
                        {
                            if (tb.TextTrimming == TextTrimming.CharacterEllipsis) continue; // Message col trims by design
                            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                            // pill text sits inside a padded Border; measure its parent border too
                            var avail = inner;
                            if (tb.Parent is StackPanel sp && sp.Parent is Border pill)
                                avail = inner - pill.Padding.Left - pill.Padding.Right - pill.BorderThickness.Left - pill.BorderThickness.Right
                                        - (pill.Parent is Border ? 0 : 0);
                            if (tb.DesiredSize.Width > avail + 0.5)
                                failures.Add($"{w}px '{cell.Column.Header}' text '{tb.Text}' needs {tb.DesiredSize.Width:F0} > {avail:F0}");
                        }
                        foreach (var tx in VisualDescendants(cell).OfType<TextBox>())
                        {
                            var ft = new FormattedText(tx.Text, System.Globalization.CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight, new Typeface(tx.FontFamily, tx.FontStyle, tx.FontWeight, tx.FontStretch),
                                tx.FontSize, Brushes.Black, 1.0);
                            var need = ft.Width + tx.Padding.Left + tx.Padding.Right + 2; // + border
                            if (need > inner + 0.5)
                                failures.Add($"{w}px '{cell.Column.Header}' input '{tx.Text}' needs {need:F0} > {inner:F0}");
                        }
                        foreach (var cb in VisualDescendants(cell).OfType<ComboBox>())
                        {
                            cb.ApplyTemplate();
                            var cp = FindVisualChild<ContentPresenter>(cb);
                            if (cp == null || cb.SelectedItem == null) continue;
                            cp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                            // combo reserves ~38 px for padding+arrow inside the cell
                            var need = cp.DesiredSize.Width + 38;
                            if (need > inner + 0.5)
                                failures.Add($"{w}px '{cell.Column.Header}' combo '{cb.SelectedItem}' needs {need:F0} > {inner:F0}");
                        }
                    }
                    Assert.True(failures.Count == 0, string.Join("\n", failures));
                }
                finally { SettleThenClose(win); }
            }
        });
    }

    [Fact]
    public void Batch_Progress_Recounts_On_Add_Edit_And_Delete()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            var prevConfirm = MainWindow.ConfirmRemoveRow;
            MainWindow.ConfirmRemoveRow = _ => true;
            try
            {
                var issued = Find<TextBlock>(win, "TxtIssuedCount");
                Assert.Equal("No rows yet", issued.Text);

                // Add a content row -> counts appear.
                var row = AddRow(win, "75000031", "Count Person", "NeedsReview");
                win.UpdateLayout();
                Assert.Equal("0 of 1 issued", issued.Text);
                Assert.Contains("1 to review", Find<TextBlock>(win, "TxtRemaining").Text);

                // Edit the row (persist path) -> recount.
                win.PersistBatchRow(row);
                row.Name = "Count Person Two";
                win.UpdateLayout();
                Assert.Equal("0 of 1 issued", issued.Text);

                // Delete -> back to empty state.
                var dg = Find<DataGrid>(win, "DgBatch");
                dg.SelectedItem = row;
                win.BatchDelRow_Click(win.FindName("BtnRemoveSelected"), null!);
                win.UpdateLayout();
                Assert.Equal("No rows yet", issued.Text);
            }
            finally { MainWindow.ConfirmRemoveRow = prevConfirm; SettleThenClose(win); }
        });
    }

    [Fact]
    public void Batch_Issue_States_Screenshots()
    {
        WpfSta.Run(() =>
        {
            Directory.CreateDirectory(ShotsDir());
            var win = NewShownBatch(1280, 800);
            try
            {
                AddRow(win, "77000001", "Aisha Rahman", "NeedsReview");
                AddRow(win, "77000002", "Karim Uddin", "NeedsReview");
                AddRow(win, "77000003", "Fatema Khan", "Issued");
                win.UpdateBatchSummary();
                win.UpdateLayout();
                SaveWindow(win, Path.Combine(ShotsDir(), "batch-locked-1280x800.png"));

                win.BatchRows[0].Approved = true;
                win.BatchRows[1].Status = "Skipped";
                win.UpdateBatchSummary();
                win.UpdateLayout();
                SaveWindow(win, Path.Combine(ShotsDir(), "batch-unlocked-1280x800.png"));
            }
            finally { SettleThenClose(win); }
        });
    }

    // ---------- FIX 5: batches dropdown + Manage batches ----------

    /// <summary>Creates n sessions directly in the store; returns their ids.</summary>
    private static List<long> SeedSessions(MainWindow win, int n, string prefix = "Seed")
    {
        var ids = new List<long>();
        for (var i = 0; i < n; i++)
            ids.Add(win.Svc.Store.CreateBatchSession($"{prefix} {i:000}"));
        return ids;
    }

    private static void DeleteSessions(MainWindow win, IEnumerable<long> ids)
    {
        foreach (var id in ids) { try { win.Svc.Store.DeleteBatchSession(id); } catch { } }
    }

    [Fact]
    public void Batch_Dropdown_Shows_Only_Recent_And_Stays_Fast_With_200()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            List<long> ids = new();
            try
            {
                ids = SeedSessions(win, 200);

                // Recency query returns at most the page size, newest first.
                var recent = win.Svc.Store.RecentBatchSessionSummaries(15);
                Assert.True(recent.Count <= 15);
                Assert.Equal(ids[^1], recent[0].Id);   // newest seed is highest id

                // Opening the dropdown builds a bounded menu quickly.
                var btn = (Button)win.FindName("BtnBatches")!;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                sw.Stop();
                Assert.True(sw.ElapsedMilliseconds < 1000,
                    $"dropdown took {sw.ElapsedMilliseconds} ms with 200 sessions");
            }
            finally
            {
                DeleteSessions(win, ids);
                // close any open context menu
                foreach (var m in VisualDescendants(win).OfType<ContextMenu>()) m.IsOpen = false;
                SettleThenClose(win);
            }
        });
    }

    [Fact]
    public void ManageBatches_Lists_Renames_Deletes_And_Opens()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            List<long> ids = new();
            IDForge.Dialogs.ManageBatchesWindow? dlg = null;
            try
            {
                ids = SeedSessions(win, 3, "Manage");
                var opened = new List<long>();
                dlg = new IDForge.Dialogs.ManageBatchesWindow(win, win.Svc.Store,
                    currentSessionId: 0, onOpen: opened.Add);
                dlg.Show();
                dlg.UpdateLayout();

                var grid = (ListBox)dlg.FindName("LstBatches")!;
                Assert.True(grid.Items.Count >= 3);
                // newest first
                var first = Assert.IsType<IDForge.Dialogs.ManageBatchesWindow.Row>(grid.Items[0]);
                Assert.Equal(ids[^1], first.Session.Id);

                // rename via the seam
                IDForge.Dialogs.ManageBatchesWindow.NamePromptOverride =
                    (_, _, _, _, initial) => initial + " renamed";
                grid.SelectedIndex = 0;
                ((Button)dlg.FindName("BtnRename")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal("Manage 002 renamed",
                    win.Svc.Store.BatchSession(ids[2])!.Name);

                // delete via the seam (confirm -> true); reload dropped selection
                IDForge.Dialogs.ManageBatchesWindow.ConfirmDeleteOverride = (_, _, _, _, _) => true;
                grid.SelectedIndex = 0;
                ((Button)dlg.FindName("BtnDelete")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Null(win.Svc.Store.BatchSession(ids[2]));

                // open via the seam callback
                grid.SelectedIndex = 0;
                ((Button)dlg.FindName("BtnOpen")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Single(opened);
                Assert.False(dlg.IsVisible);   // closed after open
            }
            finally
            {
                IDForge.Dialogs.ManageBatchesWindow.NamePromptOverride = null;
                IDForge.Dialogs.ManageBatchesWindow.ConfirmDeleteOverride = null;
                try { dlg?.Close(); } catch { }
                DeleteSessions(win, ids);
                SettleThenClose(win);
            }
        });
    }

    /// <summary>Manage batches: Select-all checkbox, Ctrl-style multi-select,
    /// cancel-safe bulk delete — confirm states batch count + total rows and
    /// deletion removes every selected session and its rows.</summary>
    [Fact]
    public void ManageBatches_SelectAll_And_Bulk_Delete()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            List<long> ids = new();
            IDForge.Dialogs.ManageBatchesWindow? dlg = null;
            try
            {
                ids = SeedSessions(win, 4, "Bulk");
                dlg = new IDForge.Dialogs.ManageBatchesWindow(win, win.Svc.Store,
                    currentSessionId: 0, onOpen: _ => { });
                dlg.Show();
                dlg.UpdateLayout();

                var grid = (ListBox)dlg.FindName("LstBatches")!;
                var chk = (CheckBox)dlg.FindName("ChkSelectAll")!;
                Assert.Equal(SelectionMode.Extended, grid.SelectionMode);
                Assert.True(grid.Items.Count >= 4);

                // Select all via the checkbox
                chk.IsChecked = true;
                Assert.Equal(grid.Items.Count, grid.SelectedItems.Count);

                // Cancel path: nothing deleted
                string? seenBody = null;
                IDForge.Dialogs.ManageBatchesWindow.ConfirmDeleteOverride =
                    (_, _, _, body, _) => { seenBody = body; return false; };
                ((Button)dlg.FindName("BtnDelete")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Contains("row(s)", seenBody);
                Assert.NotNull(win.Svc.Store.BatchSession(ids[0]));

                // Subset selection: pick two rows directly
                grid.SelectedItems.Clear();
                grid.SelectedItems.Add(grid.Items[0]);
                grid.SelectedItems.Add(grid.Items[1]);
                Assert.Equal(2, grid.SelectedItems.Count);

                // Confirm -> both sessions and their rows are gone
                IDForge.Dialogs.ManageBatchesWindow.ConfirmDeleteOverride = (_, _, _, _, _) => true;
                ((Button)dlg.FindName("BtnDelete")!).RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                // Items are newest-first, so Items[0]/[1] are the last two seeded ids
                foreach (var id in new[] { ids[^1], ids[^2] })
                    Assert.Null(win.Svc.Store.BatchSession(id));
                Assert.NotNull(win.Svc.Store.BatchSession(ids[0]));
                Assert.NotNull(win.Svc.Store.BatchSession(ids[1]));
            }
            finally
            {
                IDForge.Dialogs.ManageBatchesWindow.ConfirmDeleteOverride = null;
                try { dlg?.Close(); } catch { }
                DeleteSessions(win, ids);
                SettleThenClose(win);
            }
        });
    }

    /// <summary>FIX: clicking a populated thumbnail opens the preview popover
    /// (preview + filename + Change/Remove); issued/processing rows lock the
    /// actions; RemovePhotoFor clears photo + processed state and persists.</summary>
    [Fact]
    public void Batch_Thumb_Popup_Preview_Change_And_Remove()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var row = AddRow(win, "78000001", "Thumb Person", "NeedsReview");
                row.PhotoPath = @"C:\photos\thumb_person.png";
                using var bmp = new SkiaSharp.SKBitmap(240, 288);
                using (var canvas = new SkiaSharp.SKCanvas(bmp))
                    canvas.Clear(new SkiaSharp.SKColor(70, 120, 200));
                row.Cutout = bmp.Copy();
                win.UpdateBatchSummary();
                win.UpdateLayout();

                var dg = (DataGrid)win.FindName("DgBatch")!;
                var thumb = VisualDescendants(dg).OfType<Border>()
                    .FirstOrDefault(b => b.Name == "ThumbBorder" && ReferenceEquals(b.DataContext, row));
                Assert.NotNull(thumb);
                Assert.True(thumb.IsVisible);

                // Click -> popover opens with preview + filename.
                thumb.RaiseEvent(new MouseButtonEventArgs(
                    Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                // The handler defers IsOpen to the dispatcher — pump until it
                // lands (full-suite runs leave the dispatcher busy).
                var popup = (Popup?)thumb.FindName("PhotoPopup");
                Assert.NotNull(popup);
                for (var i = 0; i < 40 && !popup.IsOpen; i++)
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.True(popup.IsOpen);
                var preview = VisualDescendants(popup.Child!).OfType<Image>()
                    .FirstOrDefault(i => i.Source != null);
                Assert.NotNull(preview);   // ~larger preview image rendered
                var nameBlock = VisualDescendants(popup.Child!).OfType<TextBlock>()
                    .FirstOrDefault(t => t.Text == "thumb_person.png");
                Assert.NotNull(nameBlock);
                var buttons = VisualDescendants(popup.Child!).OfType<Button>().ToList();
                Assert.Equal(2, buttons.Count);
                Assert.All(buttons, b => Assert.True(b.IsEnabled));

                // Issued rows keep preview but lock change/remove.
                row.Status = "Issued";
                Assert.All(buttons, b => Assert.False(b.IsEnabled));
                var note = VisualDescendants(popup.Child!).OfType<TextBlock>()
                    .FirstOrDefault(t => t.Text.Contains("locked"));
                Assert.NotNull(note);
                popup.IsOpen = false;

                // Back to a workable state and remove the photo.
                row.Status = "NeedsReview";
                Assert.True(row.PhotoActionsEnabled);
                win.RemovePhotoFor(row);
                Assert.Null(row.PhotoPath);
                Assert.Null(row.Cutout);
                Assert.Null(row.WindowImage);
                Assert.Null(row.CutoutPath);
                Assert.Null(row.AutoTransform);
                Assert.Equal(1.0, row.Zoom);
                Assert.Equal(0, row.OffsetX);
                Assert.False(row.Approved);
                Assert.False(row.ShowThumb);   // thumb rebuilt as empty on next refresh
                Assert.Equal("NeedsPhoto", row.Status);
                Assert.True(row.RowId != 0);   // persisted
            }
            finally { SettleThenClose(win); }
        });
    }

    /// <summary>ResetPhotoProcessing clears every processed-photo artefact so a
    /// replacement photo is re-processed from scratch.</summary>
    [Fact]
    public void Batch_ResetPhotoProcessing_Clears_All_Photo_State()
    {
        WpfSta.Run(() =>
        {
            var row = new BatchRow
            {
                Uid = "78000002", Name = "Reset Person", Status = "NeedsReview",
                PhotoPath = @"C:\photos\old.png", Approved = true,
                Zoom = 2.5, OffsetX = 30, OffsetY = -20
            };
            using var cut = new SkiaSharp.SKBitmap(100, 100);
            using var win2 = new SkiaSharp.SKBitmap(100, 100);
            row.Cutout = cut.Copy();
            row.WindowImage = win2.Copy();
            row.CutoutPath = @"C:\cache\cut.png";
            row.AutoTransform = new IDForge.Core.Photo.WindowTransform(1.5f, 4, 5);
            row.ThumbKey = (row.PhotoPath, row.CutoutPath, row.WindowImage, row.Cutout);
            MainWindow.ResetPhotoProcessing(row);
            Assert.Null(row.Cutout);
            Assert.Null(row.WindowImage);
            Assert.Null(row.CutoutPath);
            Assert.Null(row.AutoTransform);
            Assert.Equal(1.0, row.Zoom);
            Assert.Equal(0, row.OffsetX);
            Assert.Equal(0, row.OffsetY);
            Assert.False(row.Approved);
            Assert.Null(row.ThumbKey);
            Assert.Equal(@"C:\photos\old.png", row.PhotoPath);   // path kept — caller decides
        });
    }
}
