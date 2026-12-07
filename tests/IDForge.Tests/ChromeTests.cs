using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IDForge.Controls;
using IDForge.Core.Data;
using IDForge.Dialogs;
using Xunit;

namespace IDForge.Tests;

/// <summary>Custom chrome (CUSTOM_CHROME_PLAN phases 0-1): the four DialogChrome
/// windows' close buttons must be hit-test visible inside the caption, and the
/// main window must use MainWindowChrome with working min/max/close.</summary>
public class ChromeTests
{
    private static IEnumerable<T> VisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in VisualChildren<T>(child)) yield return d;
        }
    }

    private static ChromeButton? FindChromeButton(DependencyObject root, string tag)
        => VisualChildren<ChromeButton>(root).FirstOrDefault(b => b.Tag as string == tag);

    private static IEnumerable<Window> DialogWindows()
    {
        WpfTestHost.EnsureApp();
        yield return new HelpWindow();
        var store = new CardStore(Path.Combine(Path.GetTempPath(),
            "idforge-chrome-" + Guid.NewGuid().ToString("N") + ".db"));
        yield return new ManageBatchesWindow(null!, store, 0, _ => { });
        yield return new CardPreviewWindow("does-not-exist.png", "test");
        yield return new ReissueDialog("h", "b", DateOnly.FromDateTime(DateTime.Today), _ => null);
    }

    [Fact]
    public void Dialog_TitleBar_Close_Buttons_Are_HitTestVisibleInChrome()
    {
        WpfSta.Run(() =>
        {
            foreach (var win in DialogWindows())
            {
                try
                {
                    win.Show();
                    win.UpdateLayout();
                    var close = VisualChildren<Button>(win)
                        .Where(b => b.ToolTip as string == "Close").ToList();
                    Assert.NotEmpty(close);
                    Assert.All(close, b => Assert.True(
                        System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(b),
                        $"{win.GetType().Name} close button not hit-test visible"));
                }
                finally { win.Close(); }
            }
        });
    }

    [Fact]
    public void MainWindow_Uses_MainWindowChrome()
    {
        WpfSta.Run(() =>
        {
            var win = FixPassTests.NewWindow();
            try
            {
                win.Show();
                win.UpdateLayout();
                Assert.Equal(WindowStyle.None, win.WindowStyle);
                var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(win);
                Assert.NotNull(chrome);
                Assert.Equal(new Thickness(1), chrome!.GlassFrameThickness);
                Assert.Equal(36, chrome.CaptionHeight);
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Chrome_Buttons_Min_Max_Close_Work()
    {
        WpfSta.Run(() =>
        {
            var win = FixPassTests.NewWindow();
            try
            {
                win.Show();
                win.UpdateLayout();
                var min = FindChromeButton(win, "min");
                var max = FindChromeButton(win, "max");
                var close = FindChromeButton(win, "close");
                Assert.NotNull(min); Assert.NotNull(max); Assert.NotNull(close);

                max!.PerformAction();
                Assert.Equal(WindowState.Maximized, win.WindowState);
                max.PerformAction();
                Assert.Equal(WindowState.Normal, win.WindowState);

                min!.PerformAction();
                Assert.Equal(WindowState.Minimized, win.WindowState);
                win.WindowState = WindowState.Normal;

                // Max glyph tracks WindowState.
                win.WindowState = WindowState.Maximized;
                Assert.Equal("\uF2D2", max.Content);
                win.WindowState = WindowState.Normal;
                Assert.Equal("\uF2D0", max.Content);

                var closed = false;
                win.Closed += (_, _) => closed = true;
                close!.PerformAction();
                Assert.True(closed);
            }
            finally { try { win.Close(); } catch { } }
        });
    }

    [Fact]
    public void WindowBounds_Restore_Still_Works()
    {
        WpfSta.Run(() =>
        {
            var saved = AppSettings.WindowBounds;
            try
            {
                AppSettings.WindowBounds = (123.0, 45.0, 900.0, 640.0);
                var win = FixPassTests.NewWindow();
                try
                {
                    Assert.Equal(WindowStartupLocation.Manual, win.WindowStartupLocation);
                    Assert.Equal(123.0, win.Left);
                    Assert.Equal(45.0, win.Top);
                    Assert.Equal(900.0, win.Width);
                    Assert.Equal(640.0, win.Height);
                }
                finally { win.Close(); }
            }
            finally { AppSettings.WindowBounds = saved; }
        });
    }

    // ---------- Phase 2: resizable popups (CUSTOM_CHROME_PLAN §5) ----------

    private static void AssertPopupChrome(Window win)
    {
        Assert.Equal(WindowStyle.None, win.WindowStyle);
        var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(win);
        Assert.NotNull(chrome);
        Assert.Equal(new Thickness(1), chrome!.GlassFrameThickness);
        Assert.Equal(36, chrome.CaptionHeight);
    }

    [Fact]
    public void Popup_Windows_Use_PopupWindowChrome()
    {
        WpfSta.Run(() =>
        {
            var owner = FixPassTests.NewWindow();
            var db = Path.Combine(Path.GetTempPath(),
                "idforge-chrome2-" + Guid.NewGuid().ToString("N") + ".db");
            using var svc = new CardService(db);
            var crashLog = Path.Combine(Path.GetTempPath(),
                "idforge-chrome-crash-" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(crashLog, "test crash\n");
            var review = new ReviewWindow(owner,
                new System.Collections.ObjectModel.ObservableCollection<BatchRow>());
            var deleted = new DeletedRecordsWindow(svc);
            var crash = AppDialog.BuildCrashReport(null, crashLog);
            // NewCardPopupWindow's title bar is added by MainWindow's
            // BuildPopupChrome; here we assert the window-level chrome.
            var popup = new NewCardPopupWindow();
            var fixedDlg = new AppDialog { Title = "fixed" };
            try
            {
                foreach (var win in new Window[] { popup, review, deleted, crash, fixedDlg })
                {
                    win.Show();
                    win.UpdateLayout();
                    AssertPopupChrome(win);
                    win.Close();
                }
            }
            finally
            {
                try { popup.Close(); } catch { }
                try { review.Close(); } catch { }
                try { deleted.Close(); } catch { }
                try { crash.Close(); } catch { }
                try { fixedDlg.Close(); } catch { }
                owner.Close();
            }
        });
    }

    [Fact]
    public void Popup_Caption_Buttons_Min_Max_Close_Work()
    {
        WpfSta.Run(() =>
        {
            var owner = FixPassTests.NewWindow();
            var db = Path.Combine(Path.GetTempPath(),
                "idforge-chrome3-" + Guid.NewGuid().ToString("N") + ".db");
            using var svc = new CardService(db);
            var review = new ReviewWindow(owner,
                new System.Collections.ObjectModel.ObservableCollection<BatchRow>());
            var deleted = new DeletedRecordsWindow(svc);
            foreach (var win in new Window[] { review, deleted })
            {
                try
                {
                    win.Show();
                    win.UpdateLayout();
                    var min = FindChromeButton(win, "min");
                    var max = FindChromeButton(win, "max");
                    var close = FindChromeButton(win, "close");
                    Assert.NotNull(min);
                    Assert.NotNull(max);
                    Assert.NotNull(close);
                    Assert.Equal(Visibility.Visible, min!.Visibility);
                    Assert.Equal(Visibility.Visible, max!.Visibility);

                    max.PerformAction();
                    Assert.Equal(WindowState.Maximized, win.WindowState);
                    max.PerformAction();
                    Assert.Equal(WindowState.Normal, win.WindowState);
                }
                finally { try { win.Close(); } catch { } }
            }
            owner.Close();
        });
    }

    [Fact]
    public void AppDialog_NoResize_Shows_Close_Only_CrashReport_Shows_All()
    {
        WpfSta.Run(() =>
        {
            var fixedDlg = new AppDialog { Title = "fixed" };
            var crashLog = Path.Combine(Path.GetTempPath(),
                "idforge-chrome-crash2-" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(crashLog, "test crash\n");
            var crash = AppDialog.BuildCrashReport(null, crashLog);
            try
            {
                fixedDlg.Show();
                fixedDlg.UpdateLayout();
                var fmin = FindChromeButton(fixedDlg, "min");
                var fmax = FindChromeButton(fixedDlg, "max");
                var fclose = FindChromeButton(fixedDlg, "close");
                Assert.NotNull(fmin); Assert.NotNull(fmax); Assert.NotNull(fclose);
                Assert.Equal(Visibility.Collapsed, fmin!.Visibility);
                Assert.Equal(Visibility.Collapsed, fmax!.Visibility);
                Assert.Equal(Visibility.Visible, fclose!.Visibility);

                crash.Show();
                crash.UpdateLayout();
                Assert.Equal(Visibility.Visible,
                    FindChromeButton(crash, "min")!.Visibility);
                Assert.Equal(Visibility.Visible,
                    FindChromeButton(crash, "max")!.Visibility);
                Assert.Equal(Visibility.Visible,
                    FindChromeButton(crash, "close")!.Visibility);
            }
            finally
            {
                try { fixedDlg.Close(); } catch { }
                try { crash.Close(); } catch { }
            }
        });
    }

    [Fact]
    public void AppDialog_Esc_Still_Closes()
    {
        WpfSta.Run(() =>
        {
            var dlg = new AppDialog { Title = "esc" };
            try
            {
                dlg.Show();
                dlg.UpdateLayout();
                var src = PresentationSource.FromVisual(dlg);
                Assert.NotNull(src);
                var closed = false;
                dlg.Closed += (_, _) => closed = true;
                dlg.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice, src, 0,
                    System.Windows.Input.Key.Escape)
                { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                Assert.True(closed);
            }
            finally { try { dlg.Close(); } catch { } }
        });
    }
}
