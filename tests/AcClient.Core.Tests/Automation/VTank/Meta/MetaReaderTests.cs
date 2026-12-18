using System.Text;
using AcClient.Core.Automation.VTank;
using AcClient.Core.Automation.VTank.Meta;

namespace AcClient.Core.Tests.Automation.VTank.Meta;

/// <summary>Writes .met text for tests, in VirindiTank's format (CRLF line ends).</summary>
public static class Met
{
    public static string I(long v) => $"i\r\n{v}\r\n";
    public static string S(string v) => $"s\r\n{v}\r\n";
    public static string D(double v) => $"d\r\n{v.ToString(System.Globalization.CultureInfo.InvariantCulture)}\r\n";
    public static string T(string table) => "TABLE\r\n" + table;
    public static string Ba(string text) => $"ba\r\n{Encoding.UTF8.GetByteCount(text)}\r\n{text}";

    public static string Table(string[] columns, IEnumerable<string[]> rows)
    {
        var list = rows.ToList();
        var sb = new StringBuilder();
        sb.Append(columns.Length).Append("\r\n");
        foreach (var c in columns) sb.Append(c).Append("\r\n");
        foreach (var _ in columns) sb.Append("n\r\n");
        sb.Append(list.Count).Append("\r\n");
        foreach (var row in list) foreach (var v in row) sb.Append(v);
        return sb.ToString();
    }

    /// <summary>k/v data.</summary>
    public static string Kv(params (string Key, string Value)[] rows) => T(Table(["k", "v"], rows.Select(r => new[] { S(r.Key), r.Value })));

    /// <summary>K/V children (All, Any, Not, the All action).</summary>
    public static string Kids(params (int Type, string Data)[] rows) => T(Table(["K", "V"], rows.Select(r => new[] { I(r.Type), r.Data })));

    public static string File(params (string State, int CType, string CData, int AType, string AData)[] rules) =>
        "1\r\nCondAct\r\n" + Table(["CType", "AType", "CData", "AData", "State"],
            rules.Select(r => new[] { I(r.CType), I(r.AType), r.CData, r.AData, S(r.State) }));

    public static VTankMeta Parse(string text) => VTankMeta.Parse(Encoding.UTF8.GetBytes(text), "test");
}

public class MetaReaderTests
{
    [Fact]
    public void Reads_rules_with_typed_data()
    {
        var meta = Met.Parse(Met.File(
            ("Default", 17, Met.I(0x59500000), 12, Met.Kv(("o", Met.S("EnableNav")), ("v", Met.S("true")))),
            ("Default", 2, Met.Kids((6, Met.I(5)), (21, Met.Kids((7, Met.I(0))))), 5, Met.Kv(("st", Met.S("Go")), ("ret", Met.S("Default")))),
            ("Go", 13, Met.Kv(("n", Met.S("Drudge.*")), ("c", Met.I(3)), ("r", Met.D(20.5))), 9, Met.Kv(("s", Met.S("Stuck")), ("r", Met.D(2)), ("t", Met.D(60)))),
            ("Go", 26, Met.Kv(("e", Met.S("getvar[x]==1"))), 3, Met.Kids((1, Met.S("Default")), (2, Met.S("/vt echo hi"))))));

        Assert.Equal(4, meta.Rules.Count);
        Assert.Equal(["Default", "Go"], meta.States);
        var r0 = meta.Rules[0];
        Assert.Equal(MetaConditionType.LandBlockE, r0.Condition.Type);
        Assert.Equal(0x59500000, r0.Condition.Value);
        Assert.Equal(MetaActionType.SetVTOption, r0.Action.Type);
        Assert.Equal(("EnableNav", "true"), (r0.Action.Option, r0.Action.Value));

        var all = meta.Rules[1].Condition;
        Assert.Equal(2, all.Children.Count);
        Assert.Equal(MetaConditionType.Not, all.Children[1].Type);
        Assert.Equal(MetaConditionType.NavrouteEmpty, all.Children[1].Children[0].Type);
        Assert.Equal(("Go", "Default"), (meta.Rules[1].Action.State, meta.Rules[1].Action.ReturnState));

        var mobs = meta.Rules[2].Condition;
        Assert.Equal(("Drudge.*", 3, 20.5), (mobs.Name, mobs.Count, mobs.Range));
        var dog = meta.Rules[2].Action;
        Assert.Equal(("Stuck", 2.0, 60.0), (dog.State, dog.Range, dog.Seconds));

        Assert.Equal("getvar[x]==1", meta.Rules[3].Condition.Expression);
        Assert.Equal([MetaActionType.SetState, MetaActionType.ChatCommand], meta.Rules[3].Action.Children.Select(c => c.Type));
        Assert.Contains("Go", meta.Describe());
    }

    [Fact]
    public void A_byte_array_need_not_end_a_line_and_a_bom_is_skipped()
    {
        // As in a view: the XML's bytes are followed at once by the next value's type code.
        string text = "﻿" + Met.File(("Default", 1, Met.I(0), 13, Met.Kv(("n", Met.S("v")), ("x", Met.Ba("<view></view>")))));
        Assert.Contains("</view>s\r\n", text);
        var meta = Met.Parse(text);
        Assert.Equal("<view></view>", meta.Rules[0].Action.ViewXml);
    }

    [Fact]
    public void A_bare_lf_in_a_byte_array_counts_as_two_bytes()
    {
        // VTank counted line ends as CRLF even when the bytes had only LF.
        string nav = "uTank2 NAV 1.2\n4\n1\n0\n10\n20\n0\n0\n";
        string name = "Route.nav\n0\n";
        int counted = Encoding.UTF8.GetByteCount(name + nav) + (name + nav).Count(c => c == '\n');
        string text = Met.File(("Default", 1, Met.I(0), 4, $"ba\r\n{counted}\r\n{name}{nav}"));
        var meta = Met.Parse(text);
        var embedded = meta.Rules[0].Action.Nav!;
        Assert.Equal("Route.nav", embedded.Name);
        Assert.Equal(VTankNavType.Once, embedded.Route.Type);
        Assert.Single(embedded.Route.Points);
    }

    [Fact]
    public void Bad_files_say_where()
    {
        var e = Assert.Throws<MetaFormatException>(() => VTankMeta.Parse(Encoding.UTF8.GetBytes("1\r\nCondAct\r\n5\r\nCType\r\n")));
        Assert.Contains("Line", e.Message);
        Assert.Throws<MetaFormatException>(() => VTankMeta.Parse(Encoding.UTF8.GetBytes("2\r\n")));
    }

    // ------------------------------------------------------------------ the real files

    private static IEnumerable<(string File, VTankMeta Meta)> RealMetas() =>
        VTankFiles.All("*.met").Select(f => (f, VTankMeta.Load(f)));

    [Fact]
    public void Every_real_meta_reads_to_its_end()
    {
        int files = 0, rules = 0;
        foreach (var file in VTankFiles.All("*.met"))
        {
            try
            {
                var (name, table) = MetaReader.ReadFile(File.ReadAllBytes(file));
                Assert.Equal("CondAct", name);
                rules += VTankMeta.FromTable(table).Rules.Count;
            }
            catch (Exception e) { Assert.Fail($"{Path.GetFileName(file)}: {e.Message}"); }
            files++;
        }
        if (VTankFiles.Folder is null) return;
        Assert.True(files > 0);
        Assert.True(rules > files);
    }

    private static IEnumerable<MetaCondition> Flatten(MetaCondition c) => new[] { c }.Concat(c.Children.SelectMany(Flatten));
    private static IEnumerable<MetaAction> Flatten(MetaAction a) => new[] { a }.Concat(a.Children.SelectMany(Flatten));

    [Fact]
    public void Real_metas_have_the_data_shapes_the_model_reads()
    {
        var plainInt = new[] { MetaConditionType.Never, MetaConditionType.Always, MetaConditionType.MainPackSlotsLE, MetaConditionType.SecondsInStateGE,
            MetaConditionType.NavrouteEmpty, MetaConditionType.CharacterDeath, MetaConditionType.AnyVendorOpen, MetaConditionType.VendorClosed,
            MetaConditionType.NeedToBuff, MetaConditionType.LandBlockE, MetaConditionType.LandCellE, MetaConditionType.PortalspaceEnter,
            MetaConditionType.PortalspaceExit, MetaConditionType.SecondsInStatePersistGE, MetaConditionType.BurdenPercentGE, MetaConditionType.ClientDialogPopup };
        var keys = new Dictionary<MetaConditionType, string[]>
        {
            [MetaConditionType.InventoryItemCountLE] = ["n", "c"],
            [MetaConditionType.InventoryItemCountGE] = ["n", "c"],
            [MetaConditionType.MonsterNameCountWithinDistance] = ["n", "c", "r"],
            [MetaConditionType.NoMonstersWithinDistance] = ["r"],
            [MetaConditionType.Expression] = ["e"],
            [MetaConditionType.ChatMessageCapture] = ["p", "c"],
        };
        var actionKeys = new Dictionary<MetaActionType, string[]>
        {
            [MetaActionType.CallState] = ["st", "ret"],
            [MetaActionType.ExpressionAct] = ["e"],
            [MetaActionType.ChatWithExpression] = ["e"],
            [MetaActionType.WatchdogSet] = ["s", "r", "t"],
            [MetaActionType.SetVTOption] = ["o", "v"],
            [MetaActionType.GetVTOption] = ["o", "v"],
            [MetaActionType.CreateView] = ["n", "x"],
        };
        int embedded = 0;
        foreach (var (file, meta) in RealMetas())
        {
            string f = Path.GetFileName(file);
            foreach (var rule in meta.Rules)
            {
                foreach (var c in Flatten(rule.Condition))
                {
                    Assert.True(Enum.IsDefined(c.Type), $"{f}: condition {(int)c.Type}");
                    if (plainInt.Contains(c.Type)) Assert.True(c.Data.Kind == MetaValueKind.Int, $"{f}: {c.Type} data {c.Data.Kind}");
                    if (c.Type == MetaConditionType.ChatMatch) Assert.Equal(MetaValueKind.String, c.Data.Kind);
                    if (c.Type is MetaConditionType.All or MetaConditionType.Any or MetaConditionType.Not && c.Data.Kind == MetaValueKind.Table)
                        Assert.Equal(c.Data.Table!.Rows.Count, c.Children.Count);
                    if (keys.TryGetValue(c.Type, out var need)) foreach (var k in need) Assert.True(c.Args.ContainsKey(k), $"{f}: {c.Type} has no \"{k}\"");
                }
                foreach (var a in Flatten(rule.Action))
                {
                    Assert.True(Enum.IsDefined(a.Type), $"{f}: action {(int)a.Type}");
                    if (a.Type is MetaActionType.SetState or MetaActionType.ChatCommand) Assert.Equal(MetaValueKind.String, a.Data.Kind);
                    if (a.Type == MetaActionType.EmbedNav)
                    {
                        Assert.NotNull(a.Nav);
                        if (a.Nav!.Route.Points.Count > 0) embedded++; // routes with no points (a cleared route) occur too
                    }
                    if (actionKeys.TryGetValue(a.Type, out var need)) foreach (var k in need) Assert.True(a.Args.ContainsKey(k), $"{f}: {a.Type} has no \"{k}\"");
                }
            }
        }
        if (VTankFiles.Folder is not null) Assert.True(embedded > 0);
    }
}
