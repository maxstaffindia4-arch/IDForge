using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using IDForge;
using IDForge.Core.Data;
using Xunit;

namespace IDForge.Tests;

/// <summary>UID conflict handling: detection, warning actions, Review gating,
/// Replace-on-issue. All data lives in the temp IDFORGE_DATA_DIR.</summary>
[Collection("Wpf")]
public class UidConflictTests
{
    private static MainWindow NewWindow() => FixPassTests.NewWindow();

    private static void OnSta(Action work) => WpfSta.Run(work);

    private static CardStore NewStore() => new CardStore(IDForge.Core.AppPaths.DbPath);

    private static Employee AddEmployee(CardStore store, string uid, string name = "Mehdi Hasan Sakib")
    {
        var emp = new Employee
        {
            Uid = uid, Name = name, BloodGroup = "B+", Position = "Manager",
            ContractType = "Permanent", CreatedAt = DateTimeOffset.UtcNow
        };
        // insert directly — employees are created by issues in production
        using var cmd = store.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Employees (Uid, Name, BloodGroup, Position, ContractType, PhotoPath, CreatedAt)
            VALUES ($u,$n,$b,$p,$c,$ph,$ca) RETURNING Id
            """;
        cmd.Parameters.AddWithValue("$u", emp.Uid);
        cmd.Parameters.AddWithValue("$n", emp.Name);
        cmd.Parameters.AddWithValue("$b", emp.BloodGroup);
        cmd.Parameters.AddWithValue("$p", emp.Position);
        cmd.Parameters.AddWithValue("$c", emp.ContractType);
        cmd.Parameters.AddWithValue("$ph", DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", emp.CreatedAt.ToString("O"));
        emp.Id = (long)(cmd.ExecuteScalar() ?? 0L);
        using var ci = store.Connection.CreateCommand();
        ci.CommandText = """
            INSERT INTO CardIssues (EmployeeId, Version, PrintDate, ValidUntil, IssuedAt, IssueKey)
            VALUES ($e,1,'2026-11-30','2027-11-30',$ia,'test-' || $e)
            """;
        ci.Parameters.AddWithValue("$e", emp.Id);
        ci.Parameters.AddWithValue("$ia", DateTimeOffset.UtcNow.ToString("O"));
        ci.ExecuteNonQuery();
        return emp;
    }

    private static BatchRow ConflictRow(string uid, string name = "Typed Name", long id = 1)
        => new() { RowId = id, Uid = uid, Name = name, Status = "NeedsReview",
                   Position = "Clerk", Contract = "Permanent", PrintDateText = "2026-12-01" };

    // ---------- model-level ----------

    [Fact]
    public void Conflict_Warning_Text_For_Each_Kind()
    {
        var emp = new Employee { Uid = "20258323", Name = "Mehdi Hasan Sakib", BloodGroup = "B+", Position = "Manager", ContractType = "Permanent" };
        var r = ConflictRow("20258318");
        r.UidConflictEmployee = emp; r.UidConflictIssuedOn = "30 Nov 2026";
        r.UidConflict = "existing";
        Assert.Equal("20258318 already has a card: Mehdi Hasan Sakib, issued 30 Nov 2026.", r.UidConflictText);
        Assert.True(r.ShowUseSavedButton);
        r.UidConflict = "duplicate";
        Assert.Equal("Duplicate in this batch.", r.UidConflictText);
        Assert.False(r.ShowUseSavedButton);
        r.UidConflict = "burned";
        Assert.Equal("This ID was used before and is reserved.", r.UidConflictText);
        Assert.False(r.ShowUseSavedButton);
        r.UidConflict = "";
        Assert.False(r.ShowUidWarning);
    }

    [Fact]
    public void ReviewState_Conflict_Is_NeedsAttention_Until_ReplaceOnIssue()
    {
        var r = ConflictRow("20258318");
        r.UidConflict = "existing";
        Assert.Equal("NeedsAttention", r.ReviewState);
        Assert.Equal("Employee ID 20258318 already has a card.", r.ReviewErrorText);
        Assert.True(r.ReviewHasError);
        // Keep mine -> amber Replace on issue, approvable (no error)
        r.CardType = "Replace on issue";
        Assert.Equal("ReplaceOnIssue", r.ReviewState);
        Assert.Equal("", r.ReviewErrorText);
        Assert.False(r.ReviewHasError);
        // duplicate / burned also block
        r.CardType = "New card";
        r.UidConflict = "duplicate";
        Assert.Equal("NeedsAttention", r.ReviewState);
        r.UidConflict = "burned";
        Assert.Equal("NeedsAttention", r.ReviewState);
    }

    // ---------- store-level ----------

    [Fact]
    public void Burned_Uid_Is_Deleted_Employee_Only()
    {
        using var store = NewStore();
        var emp = AddEmployee(store, "20259999", "Gone Person");
        Assert.NotNull(store.FindEmployeeByUid("20259999"));
        store.SoftDeleteEmployee(emp.Id);   // soft-delete -> burned
        Assert.Null(store.FindEmployeeByUid("20259999"));
        var del = store.FindEmployeeByUidIncludingDeleted("20259999");
        Assert.NotNull(del);
        Assert.True(del!.IsDeleted);
    }

    // ---------- window-level (temp data dir) ----------

    [Fact]
    public void Batch_Detection_Flags_Existing_Duplicate_Burned()
    {
        OnSta(() =>
        {
            using var store = NewStore();
            AddEmployee(store, "20258319", "Mehdi Hasan Sakib");
            var gone = AddEmployee(store, "20257777", "Deleted Person");
            store.SoftDeleteEmployee(gone.Id);
            var w = NewWindow();
            try
            {
                var existing = ConflictRow("20258319", "Typed One", 1);
                var fresh = ConflictRow("20251111", "Fresh One", 2);
                var dupA = ConflictRow("20252222", "Dup A", 3);
                var dupB = ConflictRow("20252222", "Dup B", 4);
                var burned = ConflictRow("20257777", "Burned One", 5);
                foreach (var r in new[] { existing, fresh, dupA, dupB, burned })
                { w.BatchRows.Add(r); w.WatchBatchRow(r); }
                w.RefreshBatchDerivedForTest();

                Assert.Equal("existing", existing.UidConflict);
                Assert.Equal("Mehdi Hasan Sakib", existing.UidConflictEmployee?.Name);
                Assert.False(string.IsNullOrEmpty(existing.UidConflictIssuedOn));
                Assert.Equal("", fresh.UidConflict);
                Assert.Equal("", dupA.UidConflict);          // first occurrence is clean
                Assert.Equal("duplicate", dupB.UidConflict); // second row flagged
                Assert.Equal("burned", burned.UidConflict);
                Assert.False(burned.ShowUseSavedButton);    // no record to copy

                // unresolved existing conflict stays New card + Needs attention
                Assert.Equal("New card", existing.CardType);
                Assert.Equal("NeedsAttention", existing.ReviewState);
            }
            finally { w.Close(); }
        });
    }

    [Fact]
    public void Keep_Mine_Sets_Replace_On_Issue_And_Stays_Approavable()
    {
        OnSta(() =>
        {
            using var store = NewStore();
            AddEmployee(store, "20258321");
            var w = NewWindow();
            try
            {
                var row = ConflictRow("20258321", "Typed Name", 1);
                w.BatchRows.Add(row); w.WatchBatchRow(row);
                w.RefreshBatchDerivedForTest();
                Assert.Equal("existing", row.UidConflict);

                row.UidConflictChoice = "mine";
                w.RefreshBatchDerivedForTest();
                Assert.Equal("Replace on issue", row.CardType);
                Assert.NotEqual("NeedsAttention", row.ReviewState);
                Assert.False(row.ReviewHasError);          // approvable
                Assert.Equal("existing", row.UidConflict); // warning stays
            }
            finally { w.Close(); }
        });
    }

    [Fact]
    public void Use_Saved_Fills_Fields_And_Sets_Reissue()
    {
        OnSta(() =>
        {
            using var store = NewStore();
            var emp = AddEmployee(store, "20258328", "Mehdi Hasan Sakib");
            emp.Position = "Senior Manager"; emp.BloodGroup = "O+"; emp.ContractType = "Contract";
            // update the row directly
            using (var cmd = store.Connection.CreateCommand())
            {
                cmd.CommandText = "UPDATE Employees SET Position=$p, BloodGroup=$b, ContractType=$c WHERE Id=$i";
                cmd.Parameters.AddWithValue("$p", emp.Position);
                cmd.Parameters.AddWithValue("$b", emp.BloodGroup);
                cmd.Parameters.AddWithValue("$c", emp.ContractType);
                cmd.Parameters.AddWithValue("$i", emp.Id);
                cmd.ExecuteNonQuery();
            }
            var fresh = store.FindEmployeeByUid("20258328")!;
            var w = NewWindow();
            try
            {
                var row = ConflictRow("20258328", "Typed Name", 1);
                row.Position = "Clerk"; row.Blood = "A-"; row.Contract = "Permanent";
                w.BatchRows.Add(row); w.WatchBatchRow(row);
                w.RefreshBatchDerivedForTest();
                Assert.True(MainWindow.RowDiffersFromEmployee(row, fresh));

                w.ApplySavedEmployeeToRow(row, fresh);
                Assert.Equal("Mehdi Hasan Sakib", row.Name);
                Assert.Equal("Senior Manager", row.Position);
                Assert.Equal("O+", row.Blood);
                Assert.Equal("Contract", row.Contract);
                Assert.Equal("Re-issue", row.CardType);
                Assert.Equal("", row.UidConflict);
                Assert.Equal("Reissue", row.ReviewState);
            }
            finally { w.Close(); }
        });
    }

    [Fact]
    public void Review_Conflict_Blocks_Approve_Enables_Reissue_And_IssueBatch()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var emp = new Employee { Uid = "20258323", Name = "Mehdi Hasan Sakib", BloodGroup = "B+", Position = "Manager", ContractType = "Permanent" };
            var conflict = ConflictRow("20258323", "Typed", 1);
            conflict.UidConflict = "existing";
            conflict.UidConflictEmployee = emp;
            var ok = ConflictRow("20251111", "Fine", 2);
            var coll = new ObservableCollection<BatchRow> { conflict, ok };
            var win = new ReviewWindow(w, coll);
            win.Show();
            try
            {
                win.SelectFirstForTest();
                var cur = win.CurrentForTest!;
                Assert.Equal("NeedsAttention", cur.ReviewState);
                Assert.Equal("Employee ID 20258323 already has a card.", cur.ReviewErrorText);
                // approve path is gated by ReviewHasError -> canAct false
                Assert.True(cur.ReviewHasError);
                var state = win.IssueBatchStateForTest;
                Assert.False(state.Enabled);   // Needs attention row blocks Issue batch
                Assert.Contains("need attention", state.LockText);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    [Fact]
    public void IssueBatch_Enabled_When_Only_ReplaceOnIssue_Remains()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var row = ConflictRow("20258324", "Typed", 1);
            row.CardType = "Replace on issue";
            row.UidConflict = "existing";   // warning stays but row is approvable
            row.Approved = true;
            var coll = new ObservableCollection<BatchRow> { row };
            var win = new ReviewWindow(w, coll);
            win.Show();
            try
            {
                var cur = win.CurrentForTest ?? row;
                Assert.NotEqual("NeedsAttention", row.ReviewState);
                Assert.False(row.ReviewHasError);
                var state = win.IssueBatchStateForTest;
                Assert.True(state.Enabled);
            }
            finally { win.Close(); w.Close(); }
        });
    }

    [Fact]
    public void Replace_Dialog_Lists_Only_Changed_Fields()
    {
        OnSta(() =>
        {
            var w = FixPassTests.NewWindow();
            var emp = new Employee { Uid = "20258325", Name = "Saved Name", Position = "Manager", BloodGroup = "B+", ContractType = "Permanent", PhotoPath = "old.png" };
            var row = ConflictRow("20258325", "New Name", 1);
            row.Position = "Manager"; row.Blood = "B+"; row.Contract = "Permanent"; row.PhotoPath = "new.png";
            var body = typeof(MainWindow).GetMethod("BuildReplaceDiffBody",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new object[] { row, emp }) as UIElement;
            Assert.NotNull(body);
            var texts = new List<string>();
            void Walk(DependencyObject d)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
                {
                    var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                    if (c is TextBlock tb) texts.Add(tb.Text);
                    Walk(c);
                }
            }
            Walk(body!);
            Assert.Contains("ID 20258325 already has a card. Your details will replace it.", texts);
            Assert.Contains("Name", texts);
            Assert.Contains("Saved Name", texts);
            Assert.Contains("New Name", texts);
            Assert.Contains("Photo", texts);
            Assert.DoesNotContain("Position", texts);   // unchanged fields are hidden
            w.Close();
        });
    }

    // ---------- letters + case-insensitive matching ----------

    [Fact]
    public void Letters_Uid_Is_Valid_And_Normalizes()
    {
        Assert.True(Core.Uid.IsValid("AB1234"));
        Assert.True(Core.Uid.IsValid("ab1234"));
        Assert.False(Core.Uid.IsValid("AB"));          // too short
        Assert.False(Core.Uid.IsValid("AB-1234!"));    // symbols rejected
        Assert.Equal("AB1234", Core.Uid.Normalize("  uid AB1234  "));
        Assert.Equal("AB1234", Core.Uid.Key("ab1234"));
    }

    [Fact]
    public void Lowercase_Uid_Matches_Existing_Uppercase_Record()
    {
        OnSta(() =>
        {
            using var store = NewStore();
            AddEmployee(store, "AB1234", "Case Person");
            var w = NewWindow();
            try
            {
                var row = ConflictRow("ab1234", "Typed Name", 1);   // lowercase typed
                w.BatchRows.Add(row); w.WatchBatchRow(row);
                w.RefreshBatchDerivedForTest();
                Assert.Equal("existing", row.UidConflict);          // same warning
                Assert.Equal("Case Person", row.UidConflictEmployee?.Name);
                // typed case is preserved on the row
                Assert.Equal("ab1234", row.Uid);
            }
            finally { w.Close(); }
        });
    }

    [Fact]
    public void Duplicate_Uid_Caught_When_Case_Differs()
    {
        OnSta(() =>
        {
            var w = NewWindow();
            try
            {
                var a = ConflictRow("AB1234", "First", 1);
                var b = ConflictRow("ab1234", "Second", 2);
                w.BatchRows.Add(a); w.WatchBatchRow(a);
                w.BatchRows.Add(b); w.WatchBatchRow(b);
                w.RefreshBatchDerivedForTest();
                Assert.Equal("", a.UidConflict);
                Assert.Equal("duplicate", b.UidConflict);
            }
            finally { w.Close(); }
        });
    }

    [Fact]
    public void Snapshot_Before_Replace_Keeps_Previous_Details_In_History()
    {
        OnSta(() =>
        {
            using var store = NewStore();
            var emp = AddEmployee(store, "20258327", "Old Name");
            var w = NewWindow();
            try
            {
                var row = ConflictRow("20258327", "New Name", 1);
                w.BatchRows.Add(row); w.WatchBatchRow(row);
                w.SnapshotEmployeeBeforeReplace(row);
                var audits = store.AuditForEmployee(emp.Id, 50).Where(a => a.Action == "replace").ToList();
                Assert.Single(audits);
                Assert.Contains("Old Name", audits[0].Detail);
                Assert.Contains("uid 20258327", audits[0].Detail);
            }
            finally { w.Close(); }
        });
    }
}
