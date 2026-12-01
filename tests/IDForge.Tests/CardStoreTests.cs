using IDForge.Core.Data;
using Xunit;

namespace IDForge.Tests;

public class CardStoreTests : IDisposable
{
    private readonly string _dbPath;
    private readonly CardStore _store;

    public CardStoreTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"idcard-test-{Guid.NewGuid():N}.db");
        _store = new CardStore(_dbPath);
    }

    [Fact]
    public void Employee_Insert_And_Find_By_Uid()
    {
        var e = new Employee
        {
            Uid = "UID20250318",
            Name = "Mehdi Hasan Sakib",
            BloodGroup = "N/A",
            Position = "Technical Executive",
            ContractType = "Contractual"
        };
        var id = _store.InsertEmployee(e);
        Assert.True(id > 0);

        var found = _store.FindEmployeeByUid("UID20250318");
        Assert.NotNull(found);
        Assert.Equal("Mehdi Hasan Sakib", found!.Name);
    }

    [Fact]
    public void Duplicate_Uid_Throws()
    {
        var e = new Employee
        {
            Uid = "UID1", Name = "A", BloodGroup = "N/A",
            Position = "Intern", ContractType = "Permanent"
        };
        _store.InsertEmployee(e);
        Assert.ThrowsAny<Exception>(() => _store.InsertEmployee(e));
    }

    [Fact]
    public void Issue_Version_Increments()
    {
        var e = new Employee
        {
            Uid = "UID2", Name = "B", BloodGroup = "O+",
            Position = "Manager", ContractType = "Permanent"
        };
        var eid = _store.InsertEmployee(e);
        Assert.Equal(1, _store.NextIssueVersion(eid));
        _store.InsertIssue(new CardIssue
        {
            EmployeeId = eid, Version = 1,
            PrintDate = new DateOnly(2026, 1, 1), ValidUntil = new DateOnly(2027, 1, 1)
        });
        Assert.Equal(2, _store.NextIssueVersion(eid));
    }

    [Fact]
    public void Batch_RoundTrip()
    {
        var jobId = _store.CreateBatchJob("Test batch");
        _store.AddBatchItem(jobId, 0, "{\"uid\":\"UID9\"}");
        var items = _store.BatchItems(jobId);
        Assert.Single(items);
        Assert.Equal("Pending", items[0].Status);
        _store.SetBatchItemStatus(items[0].Id, "Approved", employeeId: 5, issueId: 7);
        items = _store.BatchItems(jobId);
        Assert.Equal("Approved", items[0].Status);
        Assert.Equal(5, items[0].EmployeeId);
    }

    /// <summary>Regression: a connection closed underneath the store (pool
    /// clears during restore, or an explicit Close) must be reopened by the
    /// next operation instead of throwing "ExecuteReader can only be called
    /// when the connection is open".</summary>
    [Fact]
    public void Store_Reopens_Closed_Connection_Transparently()
    {
        _store.Connection.Close();
        var emps = _store.AllEmployees();   // would throw before EnsureOpen
        Assert.NotNull(emps);
        Assert.Equal(System.Data.ConnectionState.Open, _store.Connection.State);
    }

    /// <summary>Default batch naming: "d MMM yyyy", then " (2)", " (3)"… per day.</summary>
    [Fact]
    public void NextDefaultBatchSessionName_SameDay_Gets_Suffix()
    {
        var today = DateTime.Now.ToString("d MMM yyyy",
            System.Globalization.CultureInfo.InvariantCulture);
        var first = _store.NextDefaultBatchSessionName();
        Assert.Equal(today, first);
        _store.CreateBatchSession(first);
        var second = _store.NextDefaultBatchSessionName();
        Assert.Equal($"{today} (2)", second);
        _store.CreateBatchSession(second);
        Assert.Equal($"{today} (3)", _store.NextDefaultBatchSessionName());
    }

    /// <summary>Regression: calls after Dispose fail fast with
    /// ObjectDisposedException instead of the cryptic connection error that
    /// fired when the window closed mid-operation.</summary>
    [Fact]
    public void Disposed_Store_Throws_ObjectDisposed()
    {
        _store.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _store.AllEmployees());
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }
}
