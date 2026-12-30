using AcClient.Core.Automation.Loot;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>What the Loot tab's pages share.</summary>
public abstract partial class LootSettingsPage : LifeTankPage
{
    public override string Tab => "Loot";

    protected LootModule Loot => Engine.Module<LootModule>();
    protected LootSettings S => Loot.Settings;
}

/// <summary>What to open and pick up, and the names always taken, never taken, or whose corpses to open.</summary>
public partial class LootPage : LootSettingsPage
{
    public override string Title => "Looting";
    public override int Order => 40;

    private VBoxContainer _nameRows = null!;
    private Label _status = null!;
    private CheckBox _enabled = null!;
    private int _list; // 0 pickup, 1 ignore, 2 corpses

    // The loot rules read these with the window closed too.
    protected override void Attach()
    {
        HookSpellNames();
        HookSkills();
    }

    protected override void Build(Control content)
    {
        _list = 0;
        var (left, right) = BuffsUi.Columns(content);
        left.AddChild(MenuKit.Heading("Looting"));
        left.AddChild(_enabled = Check("Enable looting", S.EnableLooting, v => S.EnableLooting = v));
        left.AddChild(Check("Boost loot priority (before fights)", S.BoostLootPriority, v => S.BoostLootPriority = v));
        left.AddChild(Check("Pick up items on the ground", S.LootGround, v => S.LootGround = v));
        left.AddChild(Check("Loot fellowship kills", S.LootFellowshipKills, v => S.LootFellowshipKills = v));
        left.AddChild(Check("Always loot rares", S.LootRares, v => S.LootRares = v));
        left.AddChild(Check("Only open corpses with rares", S.LootOnlyRareCorpses, v => S.LootOnlyRareCorpses = v));
        left.AddChild(Check("Only corpses in the corpse list", S.FilterCorpses, v => S.FilterCorpses = v));
        left.AddChild(Check("Close corpses when done", S.CloseCorpses, v => S.CloseCorpses = v));
        left.AddChild(LootKit.Number("Loot range (m)", S.PickupRange, 5, 100, v => { S.PickupRange = v; Changed(); }));
        left.AddChild(LootKit.Number("Keep slots free", S.MinFreeSlots, 0, 50, v => { S.MinFreeSlots = v; Changed(); }));

        right.AddChild(MenuKit.Heading("By name"));
        var listBar = new HFlowContainer(); // wraps in a narrow window instead of running off its edge
        listBar.AddThemeConstantOverride("h_separation", 6);
        listBar.AddThemeConstantOverride("v_separation", 6);
        listBar.AddChild(LootKit.Choice(new[] { "Pickup", "Ignore", "Corpses" }, 0, i => { _list = i; ShowNames(); }, 86));
        var nameField = MenuKit.Field("Name", 40);
        nameField.CustomMinimumSize = new Vector2(150, 0);
        var exact = MenuKit.Check("Exact", true);
        var count = LootKit.Spin(0, 0, 9999, _ => { }, 46);
        count.TooltipText = "Pickup list: keep picking up until this many are carried (0: no limit)";
        listBar.AddChild(nameField);
        listBar.AddChild(exact);
        listBar.AddChild(count);
        listBar.AddChild(MenuKit.Button("Add", () =>
        {
            string name = nameField.Text.Trim();
            if (name.Length == 0) return;
            Names().Add(new LootNameEntry { Name = name, ExactMatch = exact.ButtonPressed, Count = (int)count.Value });
            nameField.Text = "";
            Changed();
            ShowNames();
        }, min: 50, low: true));
        right.AddChild(listBar);
        var (nameBox, nameRows) = LootKit.List(300);
        nameBox.SizeFlagsVertical = SizeFlags.ExpandFill;
        _nameRows = nameRows;
        right.AddChild(nameBox);

        _status = MenuKit.Text("", MenuKit.Muted);
        right.AddChild(_status);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        ShowNames();
        Refresh();
    }

    /// <summary>The core has no spell table: give the host the dat's, so filters can read spell names.</summary>
    private void HookSpellNames()
    {
        if (Driver.Host.LootSpellNames is not null) return;
        Driver.Host.LootSpellNames = id =>
        {
            var root = (Godot.Engine.GetMainLoop() as SceneTree)?.Root;
            var main = root?.GetChildren().OfType<Main>().FirstOrDefault();
            return main?.Dats is { } dats ? Combat.SpellData.For(dats).Spell(id)?.Name : null;
        };
    }

    /// <summary>The core has no skill table either: VTank profile rules on skills need it to work out skill levels.</summary>
    private void HookSkills()
    {
        if (Driver.Host.LootSkillInfo is not null) return;
        AcClient.Core.World.Character.CharacterRules? rules = null;
        bool tried = false;
        Driver.Host.LootSkillInfo = id =>
        {
            if (!tried)
            {
                tried = true;
                var root = (Godot.Engine.GetMainLoop() as SceneTree)?.Root;
                var dats = root?.GetChildren().OfType<Main>().FirstOrDefault()?.Dats;
                try { rules = dats is null ? null : AcClient.Core.World.Character.CharacterRules.Load(dats.Portal); }
                catch (Exception e) { GD.PushWarning($"Skill table not loaded, so VTank skill rules won't match: {e.Message}"); }
            }
            return rules?.Skill(id);
        };
    }

    private List<LootNameEntry> Names() => _list switch { 1 => S.Ignore, 2 => S.Corpses, _ => S.Pickup };

    private void ShowNames()
    {
        LootKit.Clear(_nameRows);
        var list = Names();
        if (list.Count == 0) _nameRows.AddChild(MenuKit.Text("Empty.", MenuKit.Muted));
        foreach (var e in list)
        {
            var row = LootKit.Row(6);
            row.AddChild(MenuKit.Check("", e.Enabled, v => { e.Enabled = v; Changed(); }));
            string text = e.Name + (e.ExactMatch ? "" : "  (part of name)") + (_list == 0 && e.Count > 0 ? $"  up to {e.Count}" : "");
            var label = MenuKit.Text(text, MenuKit.Ink);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            row.AddChild(MenuKit.Button("Remove", () => { list.Remove(e); Changed(); ShowNames(); }, min: 60, low: true));
            _nameRows.AddChild(row);
        }
    }

    public override void Refresh()
    {
        _enabled.SetPressedNoSignal(S.EnableLooting);
        string state = Engine.Current == Loot ? Loot.StepText : "idle";
        _status.Text = $"Looting: {state}.  Corpses looted {Loot.CorpsesLooted}, items {Loot.ItemsLooted}, corpses near {Loot.CorpsesKnown}."
            + (Loot.Recent.Count > 0 ? $"  Last: {Loot.Recent[^1]}" : "");
    }
}
