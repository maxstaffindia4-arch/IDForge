using System.Text.Json;
using System.Text.Json.Serialization;

namespace IDForge.Core;

/// <summary>One editable validity/contract option (e.g. "Permanent", 12 months).</summary>
public sealed class ValidityRule
{
    /// <summary>Stable identity; the card stores <see cref="Label"/>, not the key.</summary>
    public string Key { get; set; } = "";
    /// <summary>Display name and the value written to employee/card records.</summary>
    public string Label { get; set; } = "";
    /// <summary>Card validity length in months from the print date.</summary>
    public int Months { get; set; }
}

/// <summary>A validity label that was renamed/removed — kept so old records still resolve.</summary>
public sealed class RetiredValidityRule
{
    public string Label { get; set; } = "";
    /// <summary>Months snapshot at retirement time (re-issue recomputes validity).</summary>
    public int Months { get; set; }
}

/// <summary>A card design template. Only the built-in Default ships for now;
/// the card designer lands later and fills in <see cref="BackgroundPath"/>.</summary>
public sealed class CardTemplateEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsBuiltIn { get; set; }
    /// <summary>Custom background image (637x1012). Null = built-in default asset.</summary>
    public string? BackgroundPath { get; set; }
}

/// <summary>
/// User-editable card options — position list, the two validity rules, retired
/// (legacy) values, and card templates — persisted to card-options.json in the
/// data dir. Stored record values are literal labels: renaming an option moves
/// the old label to the retired set so existing cards keep their text and still
/// resolve their validity months.
/// </summary>
public static class CardOptions
{
    private static readonly object Gate = new();
    private static OptionsFile _file = new();
    private static bool _loaded;

    /// <summary>Raised after any mutation is persisted; UI refreshes combos.</summary>
    public static event Action? Changed;

    // ---------------- reads ----------------

    public static IReadOnlyList<string> Positions
    {
        get { EnsureLoaded(); lock (Gate) return _file.Positions; }
    }

    /// <summary>Exactly two validity rules (normalized on load).</summary>
    public static IReadOnlyList<ValidityRule> Rules
    {
        get { EnsureLoaded(); lock (Gate) return _file.ValidityRules; }
    }

    public static IReadOnlyList<CardTemplateEntry> Templates
    {
        get { EnsureLoaded(); lock (Gate) return _file.Templates; }
    }

    public static string ActiveTemplateId
    {
        get { EnsureLoaded(); lock (Gate) return _file.ActiveTemplateId; }
    }

    public static CardTemplateEntry ActiveTemplate
    {
        get
        {
            EnsureLoaded();
            lock (Gate)
            {
                return _file.Templates.FirstOrDefault(t => t.Id == _file.ActiveTemplateId)
                    ?? _file.Templates[0];
            }
        }
    }

    /// <summary>Background image for the active template; falls back to the
    /// built-in asset when the template has none or its file is gone.</summary>
    public static string ActiveBackgroundPath
    {
        get
        {
            var t = ActiveTemplate;
            return t.BackgroundPath != null && File.Exists(t.BackgroundPath)
                ? t.BackgroundPath
                : Config.BackgroundPath;
        }
    }

    /// <summary>Retired validity labels — records may still carry them.</summary>
    public static IReadOnlyList<string> RetiredContractLabels
    {
        get { EnsureLoaded(); lock (Gate) return _file.RetiredValidity.Select(r => r.Label).ToList(); }
    }

    /// <summary>Retired position labels — records may still carry them.</summary>
    public static IReadOnlyList<string> RetiredPositionLabels
    {
        get { EnsureLoaded(); lock (Gate) return _file.RetiredPositions.ToList(); }
    }

    public static bool IsCurrentPosition(string? value)
        => value != null && Positions.Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Known to records: offered now or retired (old cards keep old labels).</summary>
    public static bool IsKnownPosition(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        EnsureLoaded();
        lock (Gate)
            return _file.Positions.Contains(value, StringComparer.OrdinalIgnoreCase)
                || _file.RetiredPositions.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsRetiredPosition(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        EnsureLoaded();
        lock (Gate)
            return !_file.Positions.Contains(value, StringComparer.OrdinalIgnoreCase)
                && _file.RetiredPositions.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsCurrentContract(string? value)
        => value != null && Rules.Any(r => LabelEq(r.Label, value));

    public static bool IsKnownContract(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        EnsureLoaded();
        lock (Gate)
            return _file.ValidityRules.Any(r => LabelEq(r.Label, value))
                || _file.RetiredValidity.Any(r => LabelEq(r.Label, value));
    }

    public static bool IsRetiredContract(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        EnsureLoaded();
        lock (Gate)
            return !_file.ValidityRules.Any(r => LabelEq(r.Label, value))
                && _file.RetiredValidity.Any(r => LabelEq(r.Label, value));
    }

    /// <summary>Months for a stored contract label: current rule, then retired
    /// snapshot, then the first rule as a last resort.</summary>
    public static int MonthsForContract(string? contractLabel)
    {
        EnsureLoaded();
        lock (Gate)
        {
            var rule = _file.ValidityRules.FirstOrDefault(r => LabelEq(r.Label, contractLabel));
            if (rule != null) return rule.Months;
            var retired = _file.RetiredValidity.FirstOrDefault(r => LabelEq(r.Label, contractLabel));
            if (retired != null) return retired.Months;
            return _file.ValidityRules.Count > 0 ? _file.ValidityRules[0].Months : Config.PermanentMonths;
        }
    }

    /// <summary>Combo items for a position field: current options, plus the
    /// stored value appended when it isn't one of them (retired label or older
    /// data) so records display and round-trip instead of showing blank.</summary>
    public static List<string> PositionOptionsFor(string? storedValue)
    {
        var list = Positions.ToList();
        if (!string.IsNullOrWhiteSpace(storedValue)
            && !list.Contains(storedValue, StringComparer.OrdinalIgnoreCase))
            list.Add(storedValue);
        return list;
    }

    /// <summary>Same as <see cref="PositionOptionsFor"/> for contract labels.</summary>
    public static List<string> ContractOptionsFor(string? storedValue)
    {
        var list = Rules.Select(r => r.Label).ToList();
        if (!string.IsNullOrWhiteSpace(storedValue)
            && !list.Contains(storedValue, StringComparer.OrdinalIgnoreCase))
            list.Add(storedValue);
        return list;
    }

    // ---------------- position mutations ----------------

    public static void AddPosition(string label)
    {
        label = (label ?? "").Trim();
        if (label.Length == 0) return;
        lock (Gate)
        {
            if (_file.Positions.Contains(label, StringComparer.OrdinalIgnoreCase))
                return;
            // Re-adding a retired label resurrects it — the retired entry
            // becomes inert while the label is current again.
            _file.Positions.Add(label);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Renames a position; the old label moves to the retired set.</summary>
    public static void RenamePosition(string oldLabel, string newLabel)
    {
        oldLabel = (oldLabel ?? "").Trim();
        newLabel = (newLabel ?? "").Trim();
        if (oldLabel.Length == 0 || newLabel.Length == 0 || LabelEq(oldLabel, newLabel)) return;
        lock (Gate)
        {
            var i = _file.Positions.FindIndex(p => LabelEq(p, oldLabel));
            if (i < 0) return;
            if (_file.Positions.Any(p => LabelEq(p, newLabel) && !LabelEq(p, oldLabel)))
                return;
            _file.Positions[i] = newLabel;
            if (!_file.RetiredPositions.Contains(oldLabel, StringComparer.OrdinalIgnoreCase))
                _file.RetiredPositions.Add(oldLabel);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Removes a position from the offered list; the label is retired
    /// so records that already use it still display and validate.</summary>
    public static void RemovePosition(string label)
    {
        label = (label ?? "").Trim();
        if (label.Length == 0) return;
        lock (Gate)
        {
            if (_file.Positions.Count <= 1) return;   // keep at least one
            var removed = _file.Positions.RemoveAll(p => LabelEq(p, label));
            if (removed == 0) return;
            if (!_file.RetiredPositions.Contains(label, StringComparer.OrdinalIgnoreCase))
                _file.RetiredPositions.Add(label);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Moves a position up (-1) or down (+1) in the offered list.</summary>
    public static void MovePosition(string label, int dir)
    {
        lock (Gate)
        {
            var i = _file.Positions.FindIndex(p => LabelEq(p, label));
            var j = i + dir;
            if (i < 0 || j < 0 || j >= _file.Positions.Count) return;
            (_file.Positions[i], _file.Positions[j]) = (_file.Positions[j], _file.Positions[i]);
            Save();
        }
        Changed?.Invoke();
    }

    // ---------------- validity rule mutations ----------------

    /// <summary>Edits rule <paramref name="index"/> (0 or 1). A label change
    /// retires the old label with a snapshot of the old months.</summary>
    public static void SetValidityRule(int index, string label, int months)
    {
        label = (label ?? "").Trim();
        if (label.Length == 0 || months < 1) return;
        lock (Gate)
        {
            if (index < 0 || index >= _file.ValidityRules.Count) return;
            var rule = _file.ValidityRules[index];
            var dup = _file.ValidityRules.Where((_, k) => k != index)
                .Any(r => LabelEq(r.Label, label));
            if (dup) return;
            if (!LabelEq(rule.Label, label))
            {
                if (!_file.RetiredValidity.Any(r => LabelEq(r.Label, rule.Label)))
                    _file.RetiredValidity.Add(new RetiredValidityRule { Label = rule.Label, Months = rule.Months });
                rule.Label = label;
            }
            rule.Months = months;
            Save();
        }
        Changed?.Invoke();
    }

    // ---------------- template mutations ----------------

    public static void SetActiveTemplate(string id)
    {
        lock (Gate)
        {
            if (!_file.Templates.Any(t => t.Id == id)) return;
            _file.ActiveTemplateId = id;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Adds a template. Until the card designer ships it reuses the
    /// built-in background; the entry exists so the list/selection plumbing is real.</summary>
    public static CardTemplateEntry AddTemplate(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) name = $"Template {_file.Templates.Count + 1}";
        CardTemplateEntry t;
        lock (Gate)
        {
            t = new CardTemplateEntry { Id = Guid.NewGuid().ToString("N")[..8], Name = name };
            _file.Templates.Add(t);
            Save();
        }
        Changed?.Invoke();
        return t;
    }

    public static void RenameTemplate(string id, string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return;
        lock (Gate)
        {
            var t = _file.Templates.FirstOrDefault(x => x.Id == id);
            if (t == null || t.IsBuiltIn) return;
            t.Name = name;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Removes a non-built-in template; the active template falls back
    /// to Default when the removed one was active.</summary>
    public static void RemoveTemplate(string id)
    {
        lock (Gate)
        {
            var t = _file.Templates.FirstOrDefault(x => x.Id == id);
            if (t == null || t.IsBuiltIn) return;
            _file.Templates.Remove(t);
            if (_file.ActiveTemplateId == id) _file.ActiveTemplateId = _file.Templates[0].Id;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Restores factory defaults for positions, rules and templates.</summary>
    public static void ResetToDefaults()
    {
        lock (Gate) { _file = DefaultFile(); Save(); }
        Changed?.Invoke();
    }

    /// <summary>Re-reads card-options.json (test seam / external edit).</summary>
    public static void Reload()
    {
        lock (Gate) { _file = Load(); _loaded = true; }
        Changed?.Invoke();
    }

    // ---------------- persistence ----------------

    private static bool LabelEq(string? a, string? b)
        => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static OptionsFile DefaultFile() => new()
    {
        Positions = new List<string>(Config.Positions),
        ValidityRules = new List<ValidityRule>
        {
            new() { Key = "permanent", Label = "Permanent", Months = Config.PermanentMonths },
            new() { Key = "contractual", Label = "Contractual", Months = Config.ContractualMonths }
        },
        RetiredValidity = new List<RetiredValidityRule>(),
        RetiredPositions = new List<string>(),
        Templates = new List<CardTemplateEntry>
        {
            new() { Id = "default", Name = "Default", IsBuiltIn = true }
        },
        ActiveTemplateId = "default"
    };

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Gate)
        {
            if (!_loaded) { _file = Load(); _loaded = true; }
        }
    }

    private static OptionsFile Load()
    {
        var f = DefaultFile();
        try
        {
            if (File.Exists(AppPaths.OptionsPath))
            {
                var s = JsonSerializer.Deserialize<OptionsFile>(File.ReadAllText(AppPaths.OptionsPath));
                if (s != null)
                {
                    if (s.Positions is { Count: > 0 }) f.Positions = s.Positions;
                    if (s.ValidityRules is { Count: >= 2 })
                        f.ValidityRules = s.ValidityRules.Take(2).ToList();
                    if (s.RetiredValidity != null) f.RetiredValidity = s.RetiredValidity;
                    if (s.RetiredPositions != null) f.RetiredPositions = s.RetiredPositions;
                    if (s.Templates is { Count: > 0 }) f.Templates = s.Templates;
                    if (!string.IsNullOrEmpty(s.ActiveTemplateId)) f.ActiveTemplateId = s.ActiveTemplateId;
                }
            }
        }
        catch { /* fall back to defaults on unreadable file */ }
        // Normalize: never zero positions, never != 2 rules, templates always
        // contain the built-in default and a valid active id.
        if (f.Positions.Count == 0) f.Positions = new List<string>(Config.Positions);
        if (f.ValidityRules.Count != 2) f.ValidityRules = DefaultFile().ValidityRules;
        if (f.Templates.All(t => t.Id != "default"))
            f.Templates.Insert(0, new CardTemplateEntry { Id = "default", Name = "Default", IsBuiltIn = true });
        if (!f.Templates.Any(t => t.Id == f.ActiveTemplateId))
            f.ActiveTemplateId = f.Templates[0].Id;
        f.Positions = f.Positions.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (f.Positions.Count == 0) f.Positions = new List<string>(Config.Positions);
        return f;
    }

    private static void Save()
    {
        try
        {
            File.WriteAllText(AppPaths.OptionsPath, JsonSerializer.Serialize(_file));
        }
        catch { /* settings are best-effort */ }
    }

    private sealed class OptionsFile
    {
        [JsonPropertyName("positions")] public List<string> Positions { get; set; } = new();
        [JsonPropertyName("validityRules")] public List<ValidityRule> ValidityRules { get; set; } = new();
        [JsonPropertyName("retiredValidity")] public List<RetiredValidityRule> RetiredValidity { get; set; } = new();
        [JsonPropertyName("retiredPositions")] public List<string> RetiredPositions { get; set; } = new();
        [JsonPropertyName("templates")] public List<CardTemplateEntry> Templates { get; set; } = new();
        [JsonPropertyName("activeTemplateId")] public string ActiveTemplateId { get; set; } = "default";
    }
}
