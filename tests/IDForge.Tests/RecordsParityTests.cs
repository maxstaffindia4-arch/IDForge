using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IDForge;
using IDForge.Controls;
using IDForge.Core;
using IDForge.Core.Data;
using Xunit;

namespace IDForge.Tests;

/// <summary>Records visual-parity tests (RECORDS_VISUAL_PARITY_PLAN D9–D20):
/// expiry pills, history timeline, Data tools, Deleted records window,
/// Re-issue/Edit-card popup, Save card as formats.</summary>
[Collection("Wpf")]
public class RecordsParityTests
{
    private static Employee Emp(string name, string contract = "Permanent")
        => new() { Uid = "", Name = name, BloodGroup = "N/A",
                   Position = "Tech", ContractType = contract };

    private static long AddEmployee(MainWindow w, Employee e)
    {
        e.Uid = "8" + Random.Shared.Next(1000000, 9999999);
        return w.Svc.Store.InsertEmployee(e);
    }

    private static void AddIssue(MainWindow w, long empId, DateOnly printDate, DateOnly validUntil)
        => w.Svc.Store.InsertIssue(new CardIssue
        {
            EmployeeId = empId, Version = 1, PrintDate = printDate,
            ValidUntil = validUntil, IssuedAt = DateTimeOffset.Now
        });

    private static MainWindow WindowWith(params (Employee Emp, DateOnly? ValidUntil)[] rows)
    {
        var w = FixPassTests.NewWindow();
        foreach (var (e, vu) in rows)
        {
            var id = AddEmployee(w, e);
            if (vu != null)
                AddIssue(w, id, Validity.TodayInDhaka().AddMonths(-1), vu.Value);
        }
        w.ShowArea("records");
        w.RefreshRecordsPublic();
        return w;
    }

    private static List<MainWindow.RecordRow> Rows(MainWindow w)
        => ((DataGrid)w.FindName("LstRecords")!).Items
            .OfType<MainWindow.RecordRow>().ToList();

    private static IEnumerable<T> VisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in VisualChildren<T>(child)) yield return d;
        }
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject root)
    {
        for (var p = node; p != null; p = VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root)) return true;
        return false;
    }

    private static void Select(MainWindow w, MainWindow.RecordRow row)
        => ((DataGrid)w.FindName("LstRecords")!).SelectedItem = row;

    // ---------- D15 expiry pills ----------

    [Fact]
    public void Pill_Labels_Active_Expires_In_N_And_Expired()
    {
        WpfSta.Run(() =>
        {
            var today = Validity.TodayInDhaka();
            var p = "Pill" + Random.Shared.Next(1000, 9999);
            var w = WindowWith(
                (Emp($"{p} Soon"), today.AddDays(10)),
                (Emp($"{p} Later"), today.AddDays(200)),
                (Emp($"{p} Past"), today.AddDays(-3)),
                (Emp($"{p} None"), null));
            try
            {
                ((TextBox)w.FindName("TxtSearch")!).Text = p;
                w.RefreshRecordsPublic();
                var rows = Rows(w);
                Assert.Equal("Expires in 10 days",
                    rows.Single(r => r.Name.Contains("Soon")).PillText);
                Assert.Equal("Expires soon",
                    rows.Single(r => r.Name.Contains("Soon")).PillKind);
                Assert.Equal("Active", rows.Single(r => r.Name.Contains("Later")).PillText);
                Assert.Equal("Expired", rows.Single(r => r.Name.Contains("Past")).PillText);
                Assert.Equal("-", rows.Single(r => r.Name.Contains("None")).PillText);
            }
            finally { w.Close(); }
        });
    }

    // ---------- D18 history timeline ----------

    [Fact]
    public void History_Shows_Audit_Events_With_Kind_Labels()
    {
        WpfSta.Run(() =>
        {
            var p = "Hist" + Random.Shared.Next(1000, 9999);
            var w = WindowWith((Emp($"{p} Target"), null));
            try
            {
                var emp = w.Svc.Store.AllEmployees().Single(e => e.Name.StartsWith(p));
                w.Svc.Store.LogAudit(emp.Id, "issue", "Issued v1");
                w.Svc.Store.LogAudit(emp.Id, "reprint", "Reprinted v1");
                w.Svc.Store.LogAudit(emp.Id, "edit", "Edited record");
                w.Svc.Store.LogAudit(emp.Id, "delete", "Soft-deleted");
                ((TextBox)w.FindName("TxtSearch")!).Text = p;
                w.RefreshRecordsPublic();
                Select(w, Rows(w).Single());

                var items = ((ItemsControl)w.FindName("LstHistory")!).ItemsSource!
                    .Cast<MainWindow.HistoryItem>().ToList();
                Assert.Equal(4, items.Count);
                // Newest first — bold action label on top, date·note below.
                Assert.Equal("Deleted", items[0].Action);
                Assert.Equal("Edited", items[1].Action);
                Assert.Equal("Reprinted", items[2].Action);
                Assert.Equal("First issued", items[3].Action);
                Assert.Contains("·", items[0].SubLine);
            }
            finally { w.Close(); }
        });
    }

    // ---------- D9/D13 New card popup ----------

    [Fact]
    public void Reissue_Opens_NewCard_Popup_Prefilled_Today()
    {
        WpfSta.Run(() =>
        {
            NewCardPopupWindow? popup = null;
            MainWindow.PopupShowOverride = p => { popup = p; p.Show(); return true; };
            try
            {
                var today = Validity.TodayInDhaka();
                var w = WindowWith((Emp("Popup Reissue Target"), today.AddMonths(6)));
                try
                {
                    var row = Rows(w).Single(r => r.Name.Contains("Popup Reissue"));
                    Select(w, row);
                    Invoke(w, "Reissue_Click");

                    Assert.NotNull(popup);
                    var page = (FrameworkElement)w.FindName("PageNewCard")!;
                    // §2 popup chrome wraps the page in a banner+bar Grid —
                    // the page itself must still be reparented inside it.
                    Assert.True(IsDescendantOf(page, (DependencyObject)popup!.Content!),
                        "PageNewCard should be inside the popup chrome");
                    // Phase 2 chrome: the popup caption carries min/max/close.
                    var cap = VisualChildren<ChromeButton>((DependencyObject)popup.Content!)
                        .Select(b => b.Tag as string).ToList();
                    Assert.Contains("min", cap);
                    Assert.Contains("max", cap);
                    Assert.Contains("close", cap);
                    Assert.Equal("Popup Reissue Target", w.TxtName.Text);
                    Assert.Equal(row.Emp.Uid, w.TxtUid.Text);
                    Assert.Equal(today.ToDateTime(TimeOnly.MinValue),
                        w.DpPrintDate.SelectedDate!.Value);
                    popup.Close(); popup = null;
                    // Page restored: PageNewCard is back under PagesHost.
                    var host = (Panel)w.FindName("PagesHost")!;
                    Assert.Contains(page, host.Children.Cast<UIElement>());
                    Assert.Equal("records", w.CurrentArea);
                }
                finally { if (popup != null) popup.Close(); w.Close(); }
            }
            finally { MainWindow.PopupShowOverride = null; }
        });
    }

    [Fact]
    public void Edit_Photo_And_Card_Keeps_Last_Print_Date()
    {
        WpfSta.Run(() =>
        {
            NewCardPopupWindow? popup = null;
            MainWindow.PopupShowOverride = p => { popup = p; p.Show(); return true; };
            try
            {
                var w = WindowWith((Emp("Popup EditCard Target"),
                    Validity.TodayInDhaka().AddYears(1)));
                try
                {
                    var row = Rows(w).Single(r => r.Name.Contains("Popup EditCard"));
                    var issue = w.Svc.Store.LatestIssue(row.Emp.Id);
                    Assert.NotNull(issue);
                    Select(w, row);
                    Invoke(w, "EditPhotoCard_Click");

                    Assert.NotNull(popup);
                    Assert.Equal(issue!.PrintDate.ToDateTime(TimeOnly.MinValue),
                        w.DpPrintDate.SelectedDate!.Value);
                    popup!.Close(); popup = null;
                }
                finally { if (popup != null) popup.Close(); w.Close(); }
            }
            finally { MainWindow.PopupShowOverride = null; }
        });
    }

    // ---------- D14 Deleted records window ----------

    [Fact]
    public void Deleted_Records_Window_Restores_Row()
    {
        WpfSta.Run(() =>
        {
            var p = "DelWin" + Random.Shared.Next(1000, 9999);
            var w = WindowWith((Emp($"{p} Gone"), null));
            IDForge.Dialogs.DeletedRecordsWindow? dlg = null;
            try
            {
                var emp = w.Svc.Store.AllEmployees().Single(e => e.Name.StartsWith(p));
                w.Svc.Store.SoftDeleteEmployee(emp.Id);
                dlg = new IDForge.Dialogs.DeletedRecordsWindow(w.Svc);
                dlg.Show();
                dlg.UpdateLayout();
                var dg = (DataGrid)dlg.FindName("DgDeleted")!;
                var items = ((System.Collections.IEnumerable)dg.ItemsSource!).Cast<object>().ToList();
                Assert.Single(items);

                // Click the row's Restore button.
                var btn = FindButton(dlg, "Restore");
                Assert.NotNull(btn);
                btn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                dlg.UpdateLayout();
                Assert.Empty(((System.Collections.IEnumerable)dg.ItemsSource!).Cast<object>());
                Assert.Contains(w.Svc.Store.AllEmployees(), e => e.Name.StartsWith(p));
            }
            finally { dlg?.Close(); w.Close(); }
        });
    }

    // ---------- D4 status bar ----------

    [Fact]
    public void Status_Bar_Shows_Cards_On_Record_And_Expiring_This_Month()
    {
        WpfSta.Run(() =>
        {
            var today = Validity.TodayInDhaka();
            var w = WindowWith((Emp("StatusBar Target"), today));
            try
            {
                // Shared temp DB accumulates employees from every test — derive
                // the expected counts the same way UpdateStatusBar does.
                var emps = w.Svc.Store.AllEmployees();
                var cards = emps.Count;   // "cards on record" = every employee row
                var expMonth = emps.Count(e =>
                {
                    var i = w.Svc.Store.LatestIssue(e.Id);
                    return i != null && i.ValidUntil.Year == today.Year
                        && i.ValidUntil.Month == today.Month;
                });
                var txt = (TextBlock)w.FindName("TxtStatusCount")!;
                Assert.Equal(
                    $"{cards} card{(cards == 1 ? "" : "s")} on record · " +
                    $"{expMonth} expire{(expMonth == 1 ? "s" : "")} this month",
                    txt.Text);
            }
            finally { w.Close(); }
        });
    }

    // ---------- binding safety (read-only RecordRow) ----------

    /// <summary>Collects WPF data-binding error traces while rows render.</summary>
    private sealed class BindingErrorListener : System.Diagnostics.TraceListener
    {
        public readonly List<string> Errors = new();
        public override void Write(string? message)
        {
            if (message != null && message.Contains("binding", StringComparison.OrdinalIgnoreCase))
                Errors.Add(message);
        }
        public override void WriteLine(string? message) => Write(message);
        public override void TraceEvent(System.Diagnostics.TraceEventCache? cache,
            string? source, System.Diagnostics.TraceEventType eType, int id, string? message)
        {
            if (eType is System.Diagnostics.TraceEventType.Error
                or System.Diagnostics.TraceEventType.Warning)
                Write(message);
        }
        public override void TraceEvent(System.Diagnostics.TraceEventCache? cache,
            string? source, System.Diagnostics.TraceEventType eType, int id, string? format,
            params object?[]? args) => TraceEvent(cache, source, eType, id,
                string.Format(format ?? "", args ?? Array.Empty<object>()));
    }

    [Fact]
    public void Records_Rows_Load_Without_Binding_Errors()
    {
        WpfSta.Run(() =>
        {
            var listener = new BindingErrorListener();
            var src = System.Diagnostics.PresentationTraceSources.DataBindingSource;
            src.Listeners.Add(listener);
            var oldLevel = src.Switch.Level;
            src.Switch.Level = System.Diagnostics.SourceLevels.All;
            MainWindow? w = null;
            try
            {
                var today = Validity.TodayInDhaka();
                w = WindowWith(
                    (Emp("BindTarget WithPos"), today.AddDays(10)),
                    (Emp("BindTarget NoIssue"), null));
                var dg = (DataGrid)w.FindName("LstRecords")!;
                // Force every row + cell container to generate, including the
                // DataGridTextColumn editing templates the grid can produce.
                dg.UpdateLayout();
                foreach (var item in dg.Items) { dg.ScrollIntoView(item); dg.UpdateLayout(); }
                dg.SelectedItem = dg.Items[0];
                dg.UpdateLayout();
                Assert.True(dg.IsReadOnly, "Records grid must be view-only (D12 edits via dialog).");
                Assert.Empty(listener.Errors);
            }
            finally
            {
                src.Listeners.Remove(listener);
                src.Switch.Level = oldLevel;
                w?.Close();
            }
        });
    }

    // ---------- D11 Save card as formats (service level) ----------

    [Fact]
    public void ExportCardAs_Writes_Png_Or_Pdf()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"idforge-png-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var db = Path.Combine(dir, "t.db");
        var photos = Path.Combine(dir, "photos");
        Directory.CreateDirectory(photos);
        using var svc = new CardService(db) { PhotoCacheDirOverride = photos };
        var emp = Emp("ExportAs Target");
        emp.Uid = "8" + Random.Shared.Next(1000000, 9999999);
        var id = svc.Store.InsertEmployee(emp);
        var issue = new CardIssue
        {
            EmployeeId = id, Version = 1,
            PrintDate = Validity.TodayInDhaka(),
            ValidUntil = Validity.CalculateValidUntil(Validity.TodayInDhaka(), "Permanent")
        };
        issue.Id = svc.Store.InsertIssue(issue);
        svc.Store.SetIssueOutputs(issue.Id, null, null);
        var loaded = svc.Store.FindEmployeeById(id)!;
        var loadedIssue = svc.Store.LatestIssue(id)!;

        var png = Path.Combine(dir, "card.png");
        svc.ExportCardAs(loaded, loadedIssue, png, pdf: false);
        var pngBytes = File.ReadAllBytes(png);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, pngBytes.Take(4).ToArray());

        var pdf = Path.Combine(dir, "card.pdf");
        svc.ExportCardAs(loaded, loadedIssue, pdf, pdf: true);
        var pdfBytes = File.ReadAllBytes(pdf);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdfBytes.Take(4).ToArray()));
    }

    // ---------- helpers ----------

    private static void Invoke(MainWindow w, string method)
        => typeof(MainWindow).GetMethod(method,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(w, new object[] { w, null! });

    private static Button? FindButton(DependencyObject root, string content)
    {
        foreach (var d in Descendants(root))
            if (d is Button b && b.Content?.ToString() == content) return b;
        return null;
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
