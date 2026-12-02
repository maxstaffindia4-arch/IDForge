using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IDForge;
using Xunit;

namespace IDForge.Tests;

/// <summary>Layout fix pass: batch grid columns/selection/scroll, conflict-row
/// expansion, Review photo field layout.</summary>
[Collection("Wpf")]
public class LayoutFixTests
{
    private static void Settle() { for (var i = 0; i < 20; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render); }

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

    private static BatchRow AddRow(MainWindow win, string uid, string name)
    {
        var row = new BatchRow { Uid = uid, Name = name, Status = "NeedsReview",
            Position = "Manager", Contract = "Permanent", PrintDateText = "2026-12-01" };
        win.WatchBatchRow(row);
        win.BatchRows.Add(row);
        return row;
    }

    [Fact]
    public void Batch_Columns_Use_Spec_Widths_And_Extended_Selection()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var dg = (DataGrid)win.FindName("DgBatch")!;
                Assert.Equal(DataGridSelectionMode.Extended, dg.SelectionMode);
                Assert.Equal(44, dg.MinRowHeight);
                var byHeader = dg.Columns.ToDictionary(c => c.Header?.ToString() ?? "", c => c);
                Assert.Equal(120.0, byHeader["Employee ID"].Width.Value);
                // Spec widths (85/115) clip the combo text; minimum unclipped widths are 105/146.
                Assert.Equal(105.0, byHeader["Blood group"].Width.Value);
                Assert.Equal(150.0, byHeader["Position"].Width.Value);
                Assert.Equal(146.0, byHeader["Contract"].Width.Value);
                Assert.Equal(105.0, byHeader["Print date"].Width.Value);
                Assert.Equal(110.0, byHeader["Card type"].Width.Value);
                Assert.Equal(130.0, byHeader["Status"].Width.Value);
                Assert.Equal(160.0, byHeader["Message"].MinWidth);
                Assert.Equal(165.0, byHeader["Employee"].MinWidth);
            }
            finally { Settle(); win.Close(); }
        });
    }

    [Fact]
    public void Batch_Page_And_Records_Page_Sit_In_ScrollViewers()
    {
        WpfSta.Run(() =>
        {
            var win = FixPassTests.NewWindow();
            try
            {
                Assert.IsType<ScrollViewer>(win.FindName("PageBatch"));
                Assert.IsType<ScrollViewer>(win.FindName("PageRecords"));
                var dg = (DataGrid)win.FindName("DgBatch")!;
                Assert.True(dg.MinHeight >= 240, $"DgBatch MinHeight={dg.MinHeight}");
                var rec = (DataGrid)win.FindName("LstRecords")!;
                Assert.True(rec.MinHeight >= 240, $"LstRecords MinHeight={rec.MinHeight}");
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Batch_Multi_Select_Keeps_Checked_Rows()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var a = AddRow(win, "20260001", "Alpha");
                var b = AddRow(win, "20260002", "Beta");
                Settle();
                a.IsSelected = true;
                b.IsSelected = true;
                Settle();
                Assert.True(a.IsSelected);
                Assert.True(b.IsSelected);
                Assert.Equal(2, win.BatchRows.Count(r => r.IsSelected));
            }
            finally { Settle(); win.Close(); }
        });
    }

    [Fact]
    public void Conflict_Row_Expands_To_Fit_Warning()
    {
        WpfSta.Run(() =>
        {
            var win = NewShownBatch(1280, 800);
            try
            {
                var row = AddRow(win, "20260003", "Gamma");
                row.UidConflict = "existing";
                Settle();
                var dg = (DataGrid)win.FindName("DgBatch")!;
                dg.UpdateLayout();
                var container = dg.ItemContainerGenerator.ContainerFromItem(row) as DataGridRow;
                Assert.NotNull(container);
                Assert.True(container!.ActualHeight >= row.UiRowHeight,
                    $"row height {container.ActualHeight} < {row.UiRowHeight}");
                Assert.True(container.ActualHeight > 44,
                    $"conflict row did not expand: {container.ActualHeight}");
            }
            finally { Settle(); win.Close(); }
        });
    }

    [Fact]
    public void Review_Photo_Field_Is_Grid_Not_StackPanel()
    {
        WpfSta.Run(() =>
        {
            var owner = FixPassTests.NewWindow();
            var coll = new System.Collections.ObjectModel.ObservableCollection<BatchRow>
            {
                new BatchRow { Uid = "20260004", Name = "Delta", Status = "NeedsReview",
                    Position = "Manager", Contract = "Permanent", PrintDateText = "2026-12-01" }
            };
            var win = new ReviewWindow(owner, coll);
            try
            {
                win.Show();
                Settle();
                var tb = (TextBox)win.FindName("TxtPhoto")!;
                Assert.IsType<Grid>(tb.Parent);
            }
            finally { win.Close(); owner.Close(); }
        });
    }
}
