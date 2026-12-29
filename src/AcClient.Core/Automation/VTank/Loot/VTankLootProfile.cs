using System.Globalization;
using System.Text;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>What a VTClassic rule does with an item it matches (VTClassic's eLootAction).</summary>
public enum VTankLootAction
{
    NoLoot = 0, Keep = 1, Salvage = 2, Sell = 3, Read = 4,
    User1 = 5, User2 = 6, User3 = 7, User4 = 8, User5 = 9,
    /// <summary>Keep until this many matching items are carried.</summary>
    KeepUpTo = 10,
}

/// <summary>
/// A VTClassic loot profile (.utl): the rules in file order, then the extra blocks (only
/// "SalvageCombine" exists). The first rule whose requirements all match decides an item.
/// </summary>
/// <remarks>
/// The format, as VTClassic writes it (every line ends CRLF):
/// <code>
/// UTL
/// 1                       file version
/// N                       rule count
///   name
///   custom expression     (always empty in practice)
///   pri;action;t1;t2;...  priority, action, then each requirement's type
///   count                 only for KeepUpTo
///   for each type: a byte length, then data lines adding up to it (each line + 2 for CRLF)
/// SalvageCombine          extra blocks: name, byte length, data
/// </code>
/// </remarks>
public sealed class VTankLootProfile
{
    public const string Magic = "UTL";
    public const string SalvageCombineBlock = "SalvageCombine";

    public int Version { get; init; }
    public IReadOnlyList<VTankLootRule> Rules { get; init; } = Array.Empty<VTankLootRule>();
    /// <summary>How salvage of each material is combined; null when the file has no such block.</summary>
    public VTankSalvageCombine? SalvageCombine { get; init; }
    /// <summary>Problems met while reading (the file ended early, a length didn't add up, an unknown block).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    /// <summary>The file ended before everything it announced was read.</summary>
    public bool Truncated { get; init; }

    public static VTankLootProfile Load(string path) => Parse(File.ReadAllBytes(path));

    public static VTankLootProfile Parse(byte[] bytes) => Parse(VTankText.Decode(bytes));

    public static VTankLootProfile Parse(string text)
    {
        var r = new Reader(text.TrimStart('﻿'));
        var warnings = new List<string>();
        if (r.Next()?.Trim() != Magic) throw new FormatException("Not a VTClassic loot profile (no UTL header).");
        int version = ParseInt(r.Next(), "version");
        if (version != 1) warnings.Add($"File version {version}; only version 1 is known.");
        int count = ParseInt(r.Next(), "rule count");
        var rules = new List<VTankLootRule>(Math.Clamp(count, 0, 4096));
        bool cut = false;
        for (int i = 0; i < count && !r.End; i++)
        {
            string name = r.Next() ?? "";
            string expression = r.Next() ?? "";
            string info = r.Next() ?? "";
            var parts = info.Split(';');
            int priority = parts.Length > 0 ? ParseIntOr(parts[0], 0) : 0;
            var action = (VTankLootAction)(parts.Length > 1 ? ParseIntOr(parts[1], 0) : 0);
            int keepCount = 0;
            if (action == VTankLootAction.KeepUpTo) keepCount = ParseIntOr(r.Next(), 0);
            var requirements = new List<VTankLootRequirement>();
            for (int p = 2; p < parts.Length; p++)
            {
                if (parts[p].Length == 0) continue;
                int type = ParseIntOr(parts[p], -1);
                if (r.End) { requirements.Add(VTankLootRequirement.Create(type, Array.Empty<string>())); continue; }
                int length = ParseIntOr(r.Next(), 0);
                var data = new List<string>();
                int got = 0;
                while (got < length && !r.End)
                {
                    string line = r.Next()!;
                    data.Add(line);
                    got += Encoding.UTF8.GetByteCount(line) + 2;
                }
                if (got < length) cut = true;
                else if (got != length) warnings.Add($"Rule \"{name}\": requirement {type} said {length} bytes, read {got}.");
                requirements.Add(VTankLootRequirement.Create(type, data));
            }
            rules.Add(new VTankLootRule
            {
                Name = name, Expression = expression, Priority = priority, Action = action, KeepCount = keepCount,
                Requirements = requirements,
            });
        }
        bool truncated = rules.Count < count || r.Overran || cut;
        if (truncated) warnings.Add($"The file ends early: {rules.Count} of {count} rules, the last may be incomplete.");

        VTankSalvageCombine? combine = null;
        while (!r.End)
        {
            string? block = r.Next();
            if (string.IsNullOrWhiteSpace(block)) continue;
            int length = ParseIntOr(r.Next(), 0);
            var data = new List<string>();
            int got = 0;
            while (got < length && !r.End)
            {
                string line = r.Next()!;
                data.Add(line);
                got += Encoding.UTF8.GetByteCount(line) + 2;
            }
            if (block == SalvageCombineBlock) combine = VTankSalvageCombine.Read(data);
            else warnings.Add($"Unknown block \"{block}\" ({length} bytes) skipped.");
        }
        return new VTankLootProfile { Version = version, Rules = rules, SalvageCombine = combine, Warnings = warnings, Truncated = truncated };
    }

    private static int ParseInt(string? s, string what) =>
        int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : throw new FormatException($"Bad {what}: \"{s}\".");

    internal static int ParseIntOr(string? s, int fallback) =>
        int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    /// <summary>Lines of the file, CR stripped.</summary>
    private sealed class Reader(string text)
    {
        private readonly string[] _lines = SplitLines(text);
        private int _at;

        public bool End => _at >= _lines.Length;
        /// <summary>A read was asked for past the end.</summary>
        public bool Overran { get; private set; }

        public string? Next()
        {
            if (_at >= _lines.Length) { Overran = true; return null; }
            return _lines[_at++];
        }

        private static string[] SplitLines(string text)
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++) if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
            // The file's last CRLF leaves one empty piece: it is not a line.
            if (lines.Length > 0 && lines[^1].Length == 0) Array.Resize(ref lines, lines.Length - 1);
            return lines;
        }
    }
}

/// <summary>One VTClassic rule: a name, an action, and requirements that must all match.</summary>
public sealed class VTankLootRule
{
    public string Name { get; init; } = "";
    /// <summary>VTClassic's custom expression line (unused by VTClassic itself; kept).</summary>
    public string Expression { get; init; } = "";
    public int Priority { get; init; }
    public VTankLootAction Action { get; init; }
    /// <summary>KeepUpTo: how many to keep.</summary>
    public int KeepCount { get; init; }
    public IReadOnlyList<VTankLootRequirement> Requirements { get; init; } = Array.Empty<VTankLootRequirement>();

    /// <summary>Turned off in the editor (a "DisabledRule" requirement set to true).</summary>
    public bool Disabled => Requirements.Any(q => q.Type == VTankLootRuleType.DisabledRule && q.Bool(0));

    /// <summary>Requirements this client can't check: the rule never matches while it has any.</summary>
    public IEnumerable<VTankLootRequirement> Unsupported => Requirements.Where(q => !q.Supported);

    public string ActionText => Action switch
    {
        VTankLootAction.KeepUpTo => $"Keep {KeepCount}",
        VTankLootAction.NoLoot => "No loot",
        _ => Action.ToString(),
    };

    public override string ToString() => $"{Name} [{ActionText}]";
}

/// <summary>
/// A profile's "SalvageCombine" block: which workmanships may go in one bag. The default ranges
/// apply to every material without its own, written like "1-6, 7-8, 9, 10".
/// </summary>
public sealed class VTankSalvageCombine
{
    public const string FallbackRanges = "1-6, 7-8, 9, 10";

    public int Version { get; init; } = 1;
    /// <summary>Ranges for materials not listed (empty: VTClassic's own default).</summary>
    public string DefaultRanges { get; init; } = "";
    /// <summary>Ranges by material id.</summary>
    public IReadOnlyDictionary<int, string> Materials { get; init; } = new Dictionary<int, string>();
    /// <summary>The block's second table (material id → value): empty in every known profile, kept as read.</summary>
    public IReadOnlyDictionary<int, string> MaterialValues { get; init; } = new Dictionary<int, string>();

    internal static VTankSalvageCombine Read(IReadOnlyList<string> lines)
    {
        int at = 0;
        string Next() => at < lines.Count ? lines[at++] : "";
        int version = VTankLootProfile.ParseIntOr(Next(), 1);
        string defaults = Next();
        var materials = new Dictionary<int, string>();
        int n = VTankLootProfile.ParseIntOr(Next(), 0);
        for (int i = 0; i < n && at < lines.Count; i++)
        {
            int material = VTankLootProfile.ParseIntOr(Next(), 0);
            materials[material] = Next();
        }
        var values = new Dictionary<int, string>();
        int m = VTankLootProfile.ParseIntOr(Next(), 0);
        for (int i = 0; i < m && at < lines.Count; i++)
        {
            int material = VTankLootProfile.ParseIntOr(Next(), 0);
            values[material] = Next();
        }
        return new VTankSalvageCombine { Version = version, DefaultRanges = defaults, Materials = materials, MaterialValues = values };
    }

    /// <summary>The ranges for one material: its own, else the profile's default, else VTClassic's.</summary>
    public IReadOnlyList<(int Min, int Max)> RangesFor(int material)
    {
        string text = Materials.TryGetValue(material, out var own) && own.Trim().Length > 0 ? own
            : DefaultRanges.Trim().Length > 0 ? DefaultRanges : FallbackRanges;
        return ParseRanges(text);
    }

    /// <summary>"1-6, 7-8, 9, 10" → (1,6) (7,8) (9,9) (10,10). Bad pieces are skipped.</summary>
    public static IReadOnlyList<(int Min, int Max)> ParseRanges(string text)
    {
        var ranges = new List<(int, int)>();
        foreach (var piece in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = piece.Split('-', StringSplitOptions.TrimEntries);
            if (!int.TryParse(ends[0], out int min)) continue;
            int max = min;
            if (ends.Length > 1 && !int.TryParse(ends[1], out max)) continue;
            if (max < min) (min, max) = (max, min);
            ranges.Add((Math.Clamp(min, 1, 10), Math.Clamp(max, 1, 10)));
        }
        return ranges;
    }
}
