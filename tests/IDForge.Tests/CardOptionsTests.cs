using IDForge.Core;
using IDForge.Core.Batch;
using Xunit;

namespace IDForge.Tests;

/// <summary>
/// CardOptions: editable positions, the two validity rules, retired (legacy)
/// labels, and card templates — persisted to card-options.json in the temp
/// IDFORGE_DATA_DIR. Every test restores factory defaults afterwards so the
/// shared static store can't leak into other tests.
/// </summary>
[Collection("Wpf")]
public class CardOptionsTests : IDisposable
{
    public CardOptionsTests() => CardOptions.ResetToDefaults();
    public void Dispose() => CardOptions.ResetToDefaults();

    [Fact]
    public void Defaults_Are_Seven_Positions_Two_Rules_One_Template()
    {
        Assert.Equal(Config.Positions, CardOptions.Positions);
        Assert.Equal(2, CardOptions.Rules.Count);
        Assert.Equal("Permanent", CardOptions.Rules[0].Label);
        Assert.Equal(12, CardOptions.Rules[0].Months);
        Assert.Equal("Contractual", CardOptions.Rules[1].Label);
        Assert.Equal(6, CardOptions.Rules[1].Months);
        var t = Assert.Single(CardOptions.Templates);
        Assert.True(t.IsBuiltIn);
        Assert.Equal("default", CardOptions.ActiveTemplateId);
        Assert.Equal(Config.BackgroundPath, CardOptions.ActiveBackgroundPath);
    }

    [Fact]
    public void RenamePosition_Keeps_Old_Label_For_Old_Records()
    {
        CardOptions.RenamePosition("Manager", "Team Lead");

        Assert.DoesNotContain("Manager", CardOptions.Positions);
        Assert.Contains("Team Lead", CardOptions.Positions);
        Assert.True(CardOptions.IsRetiredPosition("Manager"));
        Assert.True(CardOptions.IsKnownPosition("Manager"));
        Assert.DoesNotContain("Manager", CardOptions.PositionOptionsFor(null));
        Assert.Contains("Manager", CardOptions.PositionOptionsFor("Manager"));

        // Rename back is allowed and un-retires nothing permanently.
        CardOptions.RenamePosition("Team Lead", "Manager");
        Assert.Contains("Manager", CardOptions.Positions);
    }

    [Fact]
    public void RemovePosition_Retires_Label_And_Keeps_At_Least_One()
    {
        var before = CardOptions.Positions.Count;
        CardOptions.RemovePosition("Intern");
        Assert.Equal(before - 1, CardOptions.Positions.Count);
        Assert.True(CardOptions.IsRetiredPosition("Intern"));

        // Removing down to one is refused.
        while (CardOptions.Positions.Count > 1)
            CardOptions.RemovePosition(CardOptions.Positions[^1]);
        Assert.Single(CardOptions.Positions);
    }

    [Fact]
    public void AddPosition_Rejects_Duplicates_And_Retired_Collisions()
    {
        CardOptions.AddPosition("Analyst");
        Assert.Contains("Analyst", CardOptions.Positions);
        CardOptions.AddPosition("analyst");           // case-insensitive dup
        Assert.Equal(1, CardOptions.Positions.Count(p => p.Equals("Analyst", StringComparison.OrdinalIgnoreCase)));

        CardOptions.RemovePosition("Supervisor");
        CardOptions.AddPosition("Supervisor");        // retired label can return via add
        Assert.Contains("Supervisor", CardOptions.Positions);
        Assert.False(CardOptions.IsRetiredPosition("Supervisor"));
    }

    [Fact]
    public void MovePosition_Reorders_The_Offered_List()
    {
        var first = CardOptions.Positions[0];
        var second = CardOptions.Positions[1];
        CardOptions.MovePosition(first, +1);
        Assert.Equal(second, CardOptions.Positions[0]);
        Assert.Equal(first, CardOptions.Positions[1]);
    }

    [Fact]
    public void SetValidityRule_Renames_And_Snapshots_Old_Months()
    {
        CardOptions.SetValidityRule(0, "Staff", 24);

        var rule = CardOptions.Rules[0];
        Assert.Equal("Staff", rule.Label);
        Assert.Equal(24, rule.Months);

        // Old label resolves through the retired snapshot.
        Assert.True(CardOptions.IsRetiredContract("Permanent"));
        Assert.True(CardOptions.IsKnownContract("Permanent"));
        Assert.Equal(12, CardOptions.MonthsForContract("Permanent"));
        Assert.Equal(24, CardOptions.MonthsForContract("Staff"));
        Assert.Contains("Permanent", CardOptions.ContractOptionsFor("Permanent"));
        Assert.DoesNotContain("Permanent", CardOptions.ContractOptionsFor(null));
    }

    [Fact]
    public void SetValidityRule_Changing_Months_Keeps_Label()
    {
        CardOptions.SetValidityRule(1, "Contractual", 4);
        Assert.Equal("Contractual", CardOptions.Rules[1].Label);
        Assert.Equal(4, CardOptions.Rules[1].Months);
        Assert.Equal(new DateOnly(2026, 5, 15),
            Validity.CalculateValidUntil(new DateOnly(2026, 1, 15), "Contractual"));
        Assert.False(CardOptions.IsRetiredContract("Contractual"));
    }

    [Fact]
    public void Options_Persist_Across_Reload()
    {
        CardOptions.AddPosition("Engineer");
        CardOptions.RenamePosition("Manager", "Team Lead");
        CardOptions.SetValidityRule(0, "Staff", 18);

        CardOptions.Reload();   // drop in-memory state, re-read the file

        Assert.Contains("Engineer", CardOptions.Positions);
        Assert.Contains("Team Lead", CardOptions.Positions);
        Assert.True(CardOptions.IsRetiredPosition("Manager"));
        Assert.Equal("Staff", CardOptions.Rules[0].Label);
        Assert.Equal(18, CardOptions.Rules[0].Months);
    }

    [Fact]
    public void BatchValidator_Accepts_Retired_Position_And_Contract()
    {
        CardOptions.RemovePosition("Manager");
        CardOptions.SetValidityRule(0, "Staff", 12);   // "Permanent" retires
        // "Manager" position and "Permanent" contract are both retired now.
        var row = new BatchRowData("20250101", "Test Person", "O+", "Manager", "Permanent",
            "2026-01-01", null);
        var err = BatchValidator.Validate(row, new HashSet<string>(), _ => false, checkPhoto: false);
        Assert.Null(err);
    }

    [Fact]
    public void Templates_Crud_And_BuiltIn_Is_Protected()
    {
        var t = CardOptions.AddTemplate("Holiday cards");
        Assert.Equal(2, CardOptions.Templates.Count);
        Assert.False(t.IsBuiltIn);

        CardOptions.SetActiveTemplate(t.Id);
        Assert.Equal(t.Id, CardOptions.ActiveTemplateId);
        Assert.Equal(t, CardOptions.ActiveTemplate);

        CardOptions.RenameTemplate("default", "Renamed");   // built-in protected
        Assert.Equal("Default", CardOptions.Templates[0].Name);

        CardOptions.RemoveTemplate("default");              // built-in protected
        Assert.Equal(2, CardOptions.Templates.Count);

        CardOptions.RemoveTemplate(t.Id);
        Assert.Single(CardOptions.Templates);
        Assert.Equal("default", CardOptions.ActiveTemplateId);   // fell back
    }

    [Fact]
    public void Validity_Uses_Retired_Months_For_Old_Cards()
    {
        CardOptions.SetValidityRule(0, "Staff", 24);   // Permanent → Staff, 24 mo
        // A card issued earlier still says "Permanent" (retired, 12 mo snapshot).
        var until = Validity.CalculateValidUntil(new DateOnly(2026, 1, 15), "Permanent");
        Assert.Equal(new DateOnly(2027, 1, 15), until);
        until = Validity.CalculateValidUntil(new DateOnly(2026, 1, 15), "Staff");
        Assert.Equal(new DateOnly(2028, 1, 15), until);
    }
}
