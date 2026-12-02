using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IDForge;

namespace IDForge.Tests;

/// <summary>Records parity (RECORDS_VISUAL_PARITY_PLAN): the detail pane is a
/// fixed 340 px column beside the grid, always visible, with its action row
/// pinned to the bottom; the grid never overlaps it.</summary>
[Collection("Wpf")]
public class FixKPartBTests
{
    private static MainWindow NewShownRecordsWindow(int w, int h)
    {
        var win = FixPassTests.NewWindow();
        win.Width = w; win.Height = h;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = 40; win.Top = 40;
        win.Show();
        win.ShowArea("records");
        for (int i = 0; i < 10; i++)
        {
            if (win.ActualWidth > 0) break;
            var rtb = new RenderTargetBitmap(4, 4, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(win);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            win.UpdateLayout();
        }
        win.UpdateLayout();
        return win;
    }

    private static Rect BoundsIn(FrameworkElement el, FrameworkElement ancestor)
    {
        var tl = el.TransformToAncestor(ancestor).Transform(new Point(0, 0));
        return new Rect(tl, new Size(el.ActualWidth, el.ActualHeight));
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(1100, 700)]
    [InlineData(860, 620)]
    public void Records_Detail_Pane_Fixed_340_And_No_Overlap(int w, int h)
    {
        WpfSta.Run(() =>
        {
            var win = NewShownRecordsWindow(w, h);
            try
            {
                var page = (FrameworkElement)win.FindName("PageRecords")!;
                var grid = (FrameworkElement)win.FindName("LstRecords")!;
                var pane = (FrameworkElement)win.FindName("PnlRecDetail")!;
                var btnDelete = (FrameworkElement)win.FindName("BtnDeleteRec")!;

                // D17: the pane is always visible at exactly 340 px.
                Assert.Equal(Visibility.Visible, pane.Visibility);
                Assert.Equal(340.0, pane.ActualWidth, 1.0);

                // The grid ends at the pane's left edge — never overlaps it.
                var gridBounds = BoundsIn(grid, page);
                var paneBounds = BoundsIn(pane, page);
                Assert.True(gridBounds.Right <= paneBounds.Left + 0.5,
                    $"grid right {gridBounds.Right:F1} overlaps pane left {paneBounds.Left:F1}");

                // The pane's action buttons are inside the page's visible area.
                var deleteBounds = BoundsIn(btnDelete, page);
                Assert.True(deleteBounds.Bottom <= page.ActualHeight + 0.5,
                    $"Delete button bottom {deleteBounds.Bottom:F1} past page bottom {page.ActualHeight:F1}");
                Assert.True(deleteBounds.Right <= paneBounds.Right + 0.5,
                    "Delete button overflows the detail pane");
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Records_Screen_Screenshots()
    {
        WpfSta.Run(() =>
        {
            var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "docs", "redesign", "shots"));
            Directory.CreateDirectory(dir);

            foreach (var (w, h, name) in new[]
            {
                (1280, 800, "records-1280x800.png"),
                (1100, 700, "records-1100x700.png"),
                (860, 620, "records-860x620.png")
            })
            {
                var win = NewShownRecordsWindow(w, h);
                try
                {
                    var rtb = new RenderTargetBitmap(
                        (int)Math.Ceiling(win.ActualWidth),
                        (int)Math.Ceiling(win.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(win);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(Path.Combine(dir, name));
                    enc.Save(fs);
                }
                finally { win.Close(); }
            }
        });
    }
}
