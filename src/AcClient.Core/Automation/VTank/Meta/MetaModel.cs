using System.Globalization;
using System.Text;

namespace AcClient.Core.Automation.VTank.Meta;

/// <summary>A meta rule's condition (VirindiTank's CType numbers).</summary>
public enum MetaConditionType
{
    Never = 0,
    Always = 1,
    All = 2,
    Any = 3,
    ChatMatch = 4,
    MainPackSlotsLE = 5,
    SecondsInStateGE = 6,
    NavrouteEmpty = 7,
    CharacterDeath = 8,
    AnyVendorOpen = 9,
    VendorClosed = 10,
    InventoryItemCountLE = 11,
    InventoryItemCountGE = 12,
    MonsterNameCountWithinDistance = 13,
    MonsterPriorityCountWithinDistance = 14,
    NeedToBuff = 15,
    NoMonstersWithinDistance = 16,
    LandBlockE = 17,
    LandCellE = 18,
    PortalspaceEnter = 19,
    PortalspaceExit = 20,
    Not = 21,
    SecondsInStatePersistGE = 22,
    TimeLeftOnSpellGE = 23,
    BurdenPercentGE = 24,
    DistAnyRoutePtGE = 25,
    Expression = 26,
    ClientDialogPopup = 27,
    ChatMessageCapture = 28,
}

/// <summary>A meta rule's action (VirindiTank's AType numbers).</summary>
public enum MetaActionType
{
    None = 0,
    SetState = 1,
    ChatCommand = 2,
    All = 3,
    EmbedNav = 4,
    CallState = 5,
    ReturnFromCall = 6,
    ExpressionAct = 7,
    ChatWithExpression = 8,
    WatchdogSet = 9,
    WatchdogClear = 10,
    GetVTOption = 11,
    SetVTOption = 12,
    CreateView = 13,
    DestroyView = 14,
    DestroyAllViews = 15,
}

/// <summary>
/// Shared by conditions and actions: the raw data value, plus its k/v arguments when the data is
/// a k/v table, and typed reads of them.
/// </summary>
public abstract class MetaPart
{
    protected MetaPart(MetaValue data)
    {
        Data = data;
        if (data.Table is { } t && t.Has("k")) Args = t.KeyValues();
    }

    /// <summary>The data exactly as read.</summary>
    public MetaValue Data { get; }
    /// <summary>The k/v arguments ("n" a name, "c" a count, "r" a range, ...); empty when the data is a plain value.</summary>
    public IReadOnlyDictionary<string, MetaValue> Args { get; } = new Dictionary<string, MetaValue>();

    public string Str(string key) => Args.TryGetValue(key, out var v) ? v.Text : "";
    public double Num(string key) => Args.TryGetValue(key, out var v) ? v.Double : 0;
    public int Int(string key) => Args.TryGetValue(key, out var v) ? v.Int : 0;

    protected static string N(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>One condition, with typed reads of its data.</summary>
public sealed class MetaCondition : MetaPart
{
    public MetaCondition(MetaConditionType type, MetaValue data) : base(data)
    {
        Type = type;
        if (type is MetaConditionType.All or MetaConditionType.Any or MetaConditionType.Not && data.Table is { } t && t.Has("K"))
        {
            int k = t.Column("K"), v = t.Column("V");
            foreach (var row in t.Rows) Children.Add(new MetaCondition((MetaConditionType)row[k].Int, row[v]));
        }
    }

    public MetaConditionType Type { get; }
    /// <summary>All, Any, Not: the conditions inside (Not has one).</summary>
    public List<MetaCondition> Children { get; } = new();

    /// <summary>ChatMatch: the regular expression; ChatMessageCapture: "p".</summary>
    public string Pattern => Type == MetaConditionType.ChatMessageCapture ? Str("p") : Data.Kind == MetaValueKind.String ? Data.Text : Str("p");
    /// <summary>ChatMessageCapture: the chat colours to look at ("c", empty for all).</summary>
    public string Colors => Str("c");
    /// <summary>Plain-number data: slots, seconds, burden percent, landblock, cell.</summary>
    public long Value => Data.Long;
    /// <summary>Item and monster conditions: "n" (an item name; a monster-name regular expression).</summary>
    public string Name => Str("n");
    /// <summary>Item and monster conditions: "c".</summary>
    public int Count => Int("c");
    /// <summary>Monster and distance conditions: "r", metres.</summary>
    public double Range => Num("r");
    /// <summary>MonsterPriorityCountWithinDistance: "p", the lowest priority counted.</summary>
    public int Priority => Int("p");
    /// <summary>TimeLeftOnSpellGE: "sid" and "sec".</summary>
    public int SpellId => Int("sid");
    public double Seconds => Type == MetaConditionType.TimeLeftOnSpellGE ? Num("sec") : Data.Double;
    /// <summary>DistAnyRoutePtGE: "dist".</summary>
    public double Distance => Args.ContainsKey("dist") ? Num("dist") : Args.ContainsKey("d") ? Num("d") : Data.Double;
    /// <summary>Expression: "e".</summary>
    public string Expression => Str("e");

    public override string ToString() => Type switch
    {
        MetaConditionType.Never => "Never",
        MetaConditionType.Always => "Always",
        MetaConditionType.All => "All(" + string.Join(", ", Children) + ")",
        MetaConditionType.Any => "Any(" + string.Join(", ", Children) + ")",
        MetaConditionType.Not => "Not " + (Children.Count > 0 ? Children[0].ToString() : "?"),
        MetaConditionType.ChatMatch => $"Chat matches \"{Pattern}\"",
        MetaConditionType.ChatMessageCapture => $"Chat capture \"{Pattern}\"",
        MetaConditionType.MainPackSlotsLE => $"Main pack slots ≤ {Value}",
        MetaConditionType.SecondsInStateGE => $"Seconds in state ≥ {Value}",
        MetaConditionType.SecondsInStatePersistGE => $"Seconds in state (P) ≥ {Value}",
        MetaConditionType.NavrouteEmpty => "Nav route empty",
        MetaConditionType.CharacterDeath => "Character death",
        MetaConditionType.AnyVendorOpen => "Any vendor open",
        MetaConditionType.VendorClosed => "Vendor closed",
        MetaConditionType.InventoryItemCountLE => $"Item count \"{Name}\" ≤ {Count}",
        MetaConditionType.InventoryItemCountGE => $"Item count \"{Name}\" ≥ {Count}",
        MetaConditionType.MonsterNameCountWithinDistance => $"Monsters \"{Name}\" ≥ {Count} within {N(Range)} m",
        MetaConditionType.MonsterPriorityCountWithinDistance => $"Monsters priority ≥ {Priority} ≥ {Count} within {N(Range)} m",
        MetaConditionType.NeedToBuff => "Need to buff",
        MetaConditionType.NoMonstersWithinDistance => $"No monsters within {N(Range)} m",
        MetaConditionType.LandBlockE => $"Landblock = {Value:X8}",
        MetaConditionType.LandCellE => $"Landcell = {Value:X8}",
        MetaConditionType.PortalspaceEnter => "Portalspace entered",
        MetaConditionType.PortalspaceExit => "Portalspace exited",
        MetaConditionType.TimeLeftOnSpellGE => $"Spell {SpellId} time left ≥ {N(Seconds)} s",
        MetaConditionType.BurdenPercentGE => $"Burden ≥ {Value}%",
        MetaConditionType.DistAnyRoutePtGE => $"Distance to route ≥ {N(Distance)} m",
        MetaConditionType.Expression => "Expr: " + Expression,
        MetaConditionType.ClientDialogPopup => "Client dialog popup",
        _ => $"Condition {(int)Type}",
    };
}

/// <summary>A route embedded in a meta (EmbedNav): its name and the route.</summary>
public sealed record MetaEmbeddedNav(string Name, VTankNav Route);

/// <summary>One action, with typed reads of its data.</summary>
public sealed class MetaAction : MetaPart
{
    public MetaAction(MetaActionType type, MetaValue data) : base(data)
    {
        Type = type;
        if (type == MetaActionType.All && data.Table is { } t && t.Has("K"))
        {
            int k = t.Column("K"), v = t.Column("V");
            foreach (var row in t.Rows) Children.Add(new MetaAction((MetaActionType)row[k].Int, row[v]));
        }
        if (type == MetaActionType.EmbedNav && data.Bytes is { } bytes) Nav = ReadEmbeddedNav(bytes);
    }

    public MetaActionType Type { get; }
    /// <summary>All: the actions inside, done in order.</summary>
    public List<MetaAction> Children { get; } = new();
    /// <summary>EmbedNav: the route.</summary>
    public MetaEmbeddedNav? Nav { get; }

    /// <summary>SetState: the state; CallState: "st"; WatchdogSet: "s".</summary>
    public string State => Type switch
    {
        MetaActionType.CallState => Str("st"),
        MetaActionType.WatchdogSet => Str("s"),
        _ => Data.Kind == MetaValueKind.String ? Data.Text : Str("s"),
    };
    /// <summary>CallState: "ret", the state to come back to.</summary>
    public string ReturnState => Str("ret");
    /// <summary>ChatCommand: the line typed.</summary>
    public string Text => Data.Kind == MetaValueKind.String ? Data.Text : "";
    /// <summary>ExpressionAct, ChatWithExpression: "e".</summary>
    public string Expression => Str("e");
    /// <summary>WatchdogSet: "r" metres and "t" seconds.</summary>
    public double Range => Num("r");
    public double Seconds => Num("t");
    /// <summary>GetVTOption / SetVTOption: "o" the option, "v" the value (Set) or the variable to put it in (Get).</summary>
    public string Option => Str("o");
    public string Value => Str("v");
    /// <summary>CreateView / DestroyView: "n".</summary>
    public string ViewName => Data.Kind == MetaValueKind.String ? Data.Text : Str("n");
    /// <summary>CreateView: "x", the view's XML.</summary>
    public string ViewXml => Str("x");

    /// <summary>
    /// EmbedNav bytes: the route's name, its point count, then a .nav file. An empty one (no name,
    /// count 0, no file) is an empty route: loading it clears the route.
    /// </summary>
    public static MetaEmbeddedNav ReadEmbeddedNav(byte[] bytes)
    {
        string text = VTankText.Decode(bytes).Replace("\r\n", "\n");
        int first = text.IndexOf('\n');
        int second = first < 0 ? -1 : text.IndexOf('\n', first + 1);
        if (second < 0) throw new MetaFormatException("An embedded route is too short.");
        string name = text[..first].Trim(), rest = text[(second + 1)..];
        return new MetaEmbeddedNav(name, rest.Trim().Length == 0 ? new VTankNav { Type = VTankNavType.Once } : VTankNav.Parse(rest));
    }

    public override string ToString() => Type switch
    {
        MetaActionType.None => "None",
        MetaActionType.SetState => $"Set state \"{State}\"",
        MetaActionType.ChatCommand => $"Chat \"{Text}\"",
        MetaActionType.All => "All(" + string.Join("; ", Children) + ")",
        MetaActionType.EmbedNav => $"Load route \"{Nav?.Name}\" ({Nav?.Route.Points.Count ?? 0} points)",
        MetaActionType.CallState => $"Call state \"{State}\" (return to \"{ReturnState}\")",
        MetaActionType.ReturnFromCall => "Return from call",
        MetaActionType.ExpressionAct => "Expr: " + Expression,
        MetaActionType.ChatWithExpression => "Chat expr: " + Expression,
        MetaActionType.WatchdogSet => $"Watchdog: \"{State}\" if not {N(Range)} m in {N(Seconds)} s",
        MetaActionType.WatchdogClear => "Clear watchdog",
        MetaActionType.GetVTOption => $"Get option {Option} → {Value}",
        MetaActionType.SetVTOption => $"Set option {Option} = {Value}",
        MetaActionType.CreateView => $"Create view \"{ViewName}\"",
        MetaActionType.DestroyView => $"Destroy view \"{ViewName}\"",
        MetaActionType.DestroyAllViews => "Destroy all views",
        _ => $"Action {(int)Type}",
    };
}

/// <summary>One rule: in <see cref="State"/>, when <see cref="Condition"/> holds, do <see cref="Action"/>.</summary>
public sealed record MetaRule(string State, MetaCondition Condition, MetaAction Action, int Index)
{
    public override string ToString() => $"{Condition} → {Action}";
}

/// <summary>
/// A VirindiTank meta (.met): rules grouped by state. In the current state, the rules are
/// checked from the top each pass; one whose condition holds has its action done, once each time the state is entered.
/// The meta starts in "Default".
/// </summary>
public sealed class VTankMeta
{
    public const string DefaultState = "Default";

    public string Name { get; init; } = "";
    public List<MetaRule> Rules { get; } = new();

    /// <summary>The states in the order they first appear (Default first when it has rules).</summary>
    public IReadOnlyList<string> States => Rules.Select(r => r.State).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The rules of <paramref name="state"/> in order (state names match exactly, as in VTank).</summary>
    public IEnumerable<MetaRule> RulesFor(string state) => Rules.Where(r => r.State.Equals(state, StringComparison.Ordinal));

    public static VTankMeta Parse(byte[] bytes, string name = "")
    {
        var (_, table) = MetaReader.ReadFile(bytes);
        return FromTable(table, name);
    }

    public static VTankMeta Load(string path) => Parse(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));

    public static VTankMeta FromTable(MetaTable table, string name = "")
    {
        int ct = table.Column("CType"), at = table.Column("AType"), cd = table.Column("CData"), ad = table.Column("AData"), st = table.Column("State");
        if (ct < 0 || at < 0 || cd < 0 || ad < 0 || st < 0) throw new MetaFormatException("The table is not a meta (it needs CType, AType, CData, AData and State).");
        var meta = new VTankMeta { Name = name };
        for (int i = 0; i < table.Rows.Count; i++)
        {
            var row = table.Rows[i];
            meta.Rules.Add(new MetaRule(row[st].Text,
                new MetaCondition((MetaConditionType)row[ct].Int, row[cd]),
                new MetaAction((MetaActionType)row[at].Int, row[ad]), i));
        }
        return meta;
    }

    /// <summary>A readable listing, state by state.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        foreach (var state in States)
        {
            sb.Append('[').Append(state).AppendLine("]");
            foreach (var r in RulesFor(state)) sb.Append("  ").AppendLine(r.ToString());
        }
        return sb.ToString();
    }
}
