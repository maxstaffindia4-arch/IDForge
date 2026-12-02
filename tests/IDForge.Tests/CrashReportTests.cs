using System.IO;
using System.Windows;
using System.Windows.Controls;
using IDForge.Dialogs;
using Xunit;

namespace IDForge.Tests;

/// <summary>Crash-report dialog ("Previous session crashed"): the log must be
/// readable — multi-line, wrapped, scrollable, monospace — with the log path
/// shown above it and the buttons reachable.</summary>
[Collection("Wpf")]
public class CrashReportTests
{
    [Fact]
    public void Crash_Log_Is_Wrapped_Scrollable_And_Path_Is_Shown()
    {
        WpfSta.Run(() =>
        {
            WpfTestHost.EnsureApp();
            var dir = Path.Combine(Path.GetTempPath(), $"idforge-crash-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var log = Path.Combine(dir, "crash.log");
            // Several hundred lines, longer than the 6000-char tail window.
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < 500; i++)
                sb.AppendLine($"2026-01-01T00:00:{i % 60:00}Z INFO step {i}: " + new string('x', 80));
            File.WriteAllText(log, sb.ToString());

            var dlg = AppDialog.BuildCrashReport(null, log);
            try
            {
                dlg.Show();
                dlg.UpdateLayout();

                var box = Descendants(dlg).OfType<TextBox>().First();
                Assert.Equal("TxtCrashLog", box.Name);
                Assert.True(box.IsReadOnly);
                Assert.Equal(TextWrapping.Wrap, box.TextWrapping);
                Assert.Equal(ScrollBarVisibility.Auto, box.VerticalScrollBarVisibility);
                Assert.Equal(ScrollBarVisibility.Disabled, box.HorizontalScrollBarVisibility);
                Assert.Contains("Consolas", box.FontFamily.Source);
                Assert.True(box.ActualHeight > 100, "log box must have real height");

                // tail window: last line of the file is present
                Assert.Contains("step 499", box.Text);
                // scrolled to the end without error = last lines reachable
                var sv = FindScrollViewer(box);
                Assert.NotNull(sv);
                sv!.ScrollToEnd();
                dlg.UpdateLayout();
                Assert.True(sv.VerticalOffset > 0, "log must be scrollable");

                // path shown above the log
                var texts = AllText(dlg).ToList();
                Assert.Contains(texts, t => t.Contains(log));

                // buttons present and inside the dialog
                var labels = AllButtons(dlg).Select(b => b.Content?.ToString()).ToList();
                Assert.Contains("Copy to clipboard", labels);
                Assert.Contains("Export…", labels);
                Assert.Contains("Close", labels);
            }
            finally { dlg.Close(); }
        });
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        foreach (var d in Descendants(root))
            if (d is ScrollViewer sv) return sv;
        return null;
    }

    private static IEnumerable<string> AllText(DependencyObject root)
    {
        foreach (var d in Descendants(root))
            if (d is TextBlock tb && !string.IsNullOrEmpty(tb.Text)) yield return tb.Text;
    }

    private static IEnumerable<Button> AllButtons(DependencyObject root)
    {
        foreach (var d in Descendants(root))
            if (d is Button b) yield return b;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
            foreach (var d in Descendants(System.Windows.Media.VisualTreeHelper.GetChild(root, i)))
                yield return d;
    }
}
