using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using IDForge;
using Xunit;

namespace IDForge.Tests;

/// <summary>REVIEW_VISUAL_PARITY_PLAN rev 3 — Review window parity tests (§11.9).</summary>
[Collection("Wpf")]
public class ReviewParityTests
{
    private static ReviewWindow NewReview(MainWindow owner, params BatchRow[] rows)
    {
        var coll = new ObservableCollection<BatchRow>(rows);
        var win = new ReviewWindow(owner, coll);
        win.Show();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
        return win;
    }

    private static void OnSta(Action work) => WpfSta.Run(work);

    private static BatchRow Row(string uid, string name, string status = "NeedsReview", long id = 1,
        bool approved = false, string cardType = "New card")
        => new()
        {
            RowId = id, Uid = uid, Name = name, Status = status,
            Approved = approved, CardType = cardType,
            Position = "Manager", Contract = "Permanent",
            PrintDateText = "2026-12-01"
        };

    // ---------- §7 header progress + Issue batch gate (R6/R7) ----------

    [Fact]
    public void Progress_Counts_And_Bar_Segments_Match_Rows()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var rows = new[]
            {
                Row("81000001", "Approved One", approved: true, id: 1),
                Row("81000002", "Ready Two", id: 2),
                Row("81000003", "Bad Three", "Failed", 3),
                Row("81000004", "Skip Four", "Skipped", 4),
                Row("81000005", "Draft Five", "Draft", 5),
            };
            var win = NewReview(w, rows);
            try
            {
                var c = win.ProgressCountsForTest;
                // approved, ready, attention, processing, draft, skipped
                Assert.Equal(new[] { 1, 1, 1, 0, 1, 1 }, c);
                var seg = win.ProgressSegmentsForTest;
                Assert.Equal(new GridLength(1, GridUnitType.Star), seg.Approved.Width);
                Assert.Equal(new GridLength(1, GridUnitType.Star), seg.Ready.Width);
                Assert.Equal(new GridLength(1, GridUnitType.Star), seg.Attention.Width);
                Assert.Equal(new GridLength(0, GridUnitType.Star), seg.Processing.Width);
                Assert.Equal(new GridLength(1, GridUnitType.Star), seg.Draft.Width);
                var state = win.IssueBatchStateForTest;
                Assert.False(state.Enabled);
                Assert.Equal("1 row need attention — re-issue or skip first", state.LockText);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    [Fact]
    public void Issue_Batch_Unlocks_When_All_Approved_Or_Skipped()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var a = Row("81000011", "A", approved: true, id: 11);
            var b = Row("81000012", "B", "Skipped", 12);
            var win = NewReview(w, a, b);
            try
            {
                var state = win.IssueBatchStateForTest;
                Assert.True(state.Enabled);
                Assert.Equal("Issue batch (1)", state.Label);
                Assert.Equal("", state.LockText);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    // ---------- §1/§6 approve, skip, unapprove behaviour (R3/R5/R13/R14) ----------

    [Fact]
    public void Approve_Next_Selects_Next_Not_Approved_Row()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var a = Row("81000021", "A", id: 21);
            var b = Row("81000022", "B", id: 22);
            var c = Row("81000023", "C", "Skipped", 23);
            var win = NewReview(w, a, b, c);
            try
            {
                Assert.Same(a, win.CurrentForTest);
                win.ApproveNextForTest();
                Assert.True(a.Approved);
                Assert.Same(b, win.CurrentForTest);   // skipped C is not actionable
                win.ApproveNextForTest();
                Assert.True(b.Approved);
                Assert.Same(b, win.CurrentForTest);  // none left — stays put (R3)
            }
            finally { win.Close(); w.Close(); }
        });
    }

    [Fact]
    public void Skip_Toggles_And_Moves_To_Next_Actionable()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var a = Row("81000031", "A", id: 31);
            var b = Row("81000032", "B", id: 32);
            var win = NewReview(w, a, b);
            try
            {
                win.SkipForTest();
                Assert.Equal("Skipped", a.Status);
                Assert.Same(b, win.CurrentForTest);
                // "Include again" restores the row.
                win.SelectFirstForTest();
                win.SkipForTest();
                Assert.Equal("NeedsReview", a.Status);
                Assert.False(a.Approved);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    [Fact]
    public void Unapprove_Allowed_For_Approved_Not_Issued()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var a = Row("81000041", "A", approved: true, id: 41);
            var b = Row("81000042", "B", "Issued", 42);
            var win = NewReview(w, a, b);
            try
            {
                var btn = FindName<Button>(win, "BtnUnapprove")!;
                Assert.Equal(Visibility.Visible, btn.Visibility);
                win.UnapproveForTest();
                Assert.False(a.Approved);
                // Issued row: Unapprove hidden (R13 — can only be re-issued).
                var list = (ListBox)FindName(win, "LstRows")!;
                list.SelectedItem = b;
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Equal(Visibility.Collapsed, btn.Visibility);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    // ---------- §8 status pills ----------

    [Theory]
    [InlineData("Draft", "Draft")]
    [InlineData("NeedsReview", "Ready to review")]
    [InlineData("Failed", "Needs attention")]
    [InlineData("Processing", "Processing")]
    [InlineData("Skipped", "Skipped")]
    [InlineData("Issued", "Issued")]
    public void Review_Pill_Labels_Match_Plan(string status, string expected)
    {
        var r = new BatchRow { Uid = "81000051", Name = "Pill", Status = status };
        Assert.Equal(expected, r.ReviewPillLabel);
    }

    [Fact]
    public void Approved_And_Reissue_Pill_States()
    {
        var approved = new BatchRow { Uid = "81000052", Name = "A", Status = "NeedsReview", Approved = true };
        Assert.Equal("Approved", approved.ReviewState);
        Assert.Equal("Approved", approved.ReviewPillLabel);
        var reissue = new BatchRow { Uid = "81000053", Name = "R", Status = "NeedsReview", CardType = "Re-issue" };
        Assert.Equal("Reissue", reissue.ReviewState);
        Assert.Equal("Re-issue", reissue.ReviewPillLabel);
    }

    // ---------- §9 window sizes ----------

    [Theory]
    [InlineData(860, 620)]
    [InlineData(1100, 700)]
    [InlineData(1280, 800)]
    public void Review_Opens_At_All_Spec_Sizes(int w, int h)
    {
        OnSta(() =>
        {
            var owner = FixPassTests.NewWindow();
            var win = new ReviewWindow(owner, new ObservableCollection<BatchRow> { Row("81000061", "Size") });
            try
            {
                win.Width = w; win.Height = h;
                win.Show();
                win.UpdateLayout();
                Assert.True(win.ActualWidth >= 860 - 1);
                Assert.True(win.ActualHeight >= 620 - 1);
            }
            finally { win.Close(); owner.Close(); }
        });
    }

    // ---------- §4 filter: search + Show dropdown ----------

    [Fact]
    public void Search_And_Show_Filter_Narrow_List()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var a = Row("81000071", "Alice", id: 71);
            var b = Row("81000072", "Bob", "Failed", 72);
            var win = NewReview(w, a, b);
            try
            {
                var list = (ListBox)FindName(win, "LstRows")!;
                var search = (TextBox)FindName(win, "TxtSearch")!;
                search.Text = "bob";
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Single(list.Items.Cast<BatchRow>().ToList());
                search.Text = "";
                var cmb = (ComboBox)FindName(win, "CmbFilter")!;
                cmb.SelectedIndex = 2;   // Needs attention
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                var items = list.Items.Cast<BatchRow>().ToList();
                Assert.Single(items);
                Assert.Equal("81000072", items[0].Uid);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    // ---------- Part 4.1: search box is one control ----------

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(860, 620)]
    public void Search_Field_Fills_Box_And_Focus_Ring_On_Box(int w, int h)
    {
        OnSta(() =>
        {
            var owner = FixPassTests.NewWindow();
            var win = NewReview(owner, Row("81000081", "Search"));
            try
            {
                win.Width = w; win.Height = h;
                win.UpdateLayout();
                var box = (Border)FindName(win, "BrdSearch")!;
                var field = (TextBox)FindName(win, "TxtSearch")!;
                var ph = (TextBlock)FindName(win, "TxtSearchPlaceholder")!;
                Assert.True(field.ActualHeight >= box.ActualHeight * 0.9,
                    $"field h {field.ActualHeight} vs box {box.ActualHeight}");
                Assert.True(field.ActualWidth >= box.ActualWidth * 0.8,
                    $"field w {field.ActualWidth} vs box {box.ActualWidth}");
                // empty + unfocused -> placeholder visible
                Assert.Equal(Visibility.Visible, ph.Visibility);
                field.Focus();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                // focus ring on the outer box, not the field
                var ring = (System.Windows.Media.SolidColorBrush)box.BorderBrush;
                var expected = (System.Windows.Media.SolidColorBrush)win.FindResource("FocusRingBrush");
                Assert.Equal(expected.Color, ring.Color);
                Assert.Equal(Visibility.Collapsed, ph.Visibility);
                field.Text = "x";
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.Equal(Visibility.Collapsed, ph.Visibility);
            }
            finally { win.Close(); owner.Close(); }
        });
    }

    // ---------- Part 4.2: progress line never clipped ----------

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(860, 620)]
    public void Progress_Line_Inside_Window_And_Not_Clipped(int w, int h)
    {
        OnSta(() =>
        {
            var owner = FixPassTests.NewWindow();
            var win = NewReview(owner,
                Row("81000091", "One", approved: true, id: 91),
                Row("81000092", "Two", "Failed", 92),
                Row("81000093", "Three", id: 93));
            try
            {
                win.Width = w; win.Height = h;
                win.UpdateLayout();
                var head = (TextBlock)FindName(win, "TxtProgressHead")!;
                var rest = (TextBlock)FindName(win, "TxtProgressRest")!;
                var wr = new Rect(0, 0, win.ActualWidth, win.ActualHeight);
                var hr = head.TransformToAncestor(win).TransformBounds(
                    new Rect(0, 0, head.ActualWidth, head.ActualHeight));
                var rr = rest.TransformToAncestor(win).TransformBounds(
                    new Rect(0, 0, rest.ActualWidth, rest.ActualHeight));
                Assert.True(wr.Contains(hr), $"head {hr} outside {wr}");
                Assert.True(wr.Contains(rr), $"rest {rr} outside {wr}");
                // text must not exceed its column: rendered width <= window width
                Assert.True(head.ActualWidth <= win.ActualWidth);
                Assert.True(rest.ActualWidth <= win.ActualWidth);
            }
            finally { win.Close(); owner.Close(); }
        });
    }

    private static DependencyObject? FindName(DependencyObject root, string name)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is FrameworkElement fe && fe.Name == name) return fe;
            if (child is DependencyObject d)
            {
                var r = FindName(d, name);
                if (r != null) return r;
            }
        }
        return null;
    }

    private static T? FindName<T>(DependencyObject root, string name) where T : DependencyObject
        => FindName(root, name) as T;
}
