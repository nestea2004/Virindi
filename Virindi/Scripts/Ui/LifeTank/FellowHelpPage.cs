using AcClient.Core.Automation;
using AcClient.Core.Automation.Buffs;
using AcClient.Core.Dat.Spells;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>Looking after others: healing and infusing the fellowship, answering its requests, and the buddies to keep buffed.</summary>
public partial class FellowHelpPage : LifeTankPage
{
    public override string Title => "Heal and buff";
    public override string Tab => "Fellows";
    public override int Order => 60;

    private BuddyRebuffModule _buddy = null!;
    private MenuTable _buddyBuffs = null!;
    private int _spellCount = -1, _knownCount = -1;
    private IBotHost Host => Engine.Host;

    protected override void Build(Control content)
    {
        BuffsUi.EnsureSpellTable(Driver);
        _buddy = Engine.Module<BuddyRebuffModule>();
        var b = _buddy.Settings;
        var fellow = Engine.Module<FellowHealModule>().Settings;
        var requests = Engine.Module<AcClient.Core.Automation.FellowCommands.FellowCommandModule>().Settings;
        var (left, right) = BuffsUi.Columns(content);
        left.AddChild(MenuKit.Heading("Heal the fellowship"));
        left.AddChild(MenuKit.Check("Heal fellows", fellow.HealFellow, on => { fellow.HealFellow = on; Changed(); }));
        left.AddChild(MenuKit.Check("Revitalize fellows", fellow.StamFellow, on => { fellow.StamFellow = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Heal fellows at health", 0, 100, 1, fellow.FellowHealthThreshold, BuffsUi.Percent, v => fellow.FellowHealthThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Revitalize fellows at stamina", 0, 100, 1, fellow.FellowStamThreshold, BuffsUi.Percent, v => fellow.FellowStamThreshold = (int)v, Changed));
        left.AddChild(MenuKit.Check("Infuse mana to fellows", fellow.ManaFellow, on => { fellow.ManaFellow = on; Changed(); }));
        left.AddChild(BuffsUi.Slider("Give mana at", 0, 100, 1, fellow.FellowManaThreshold, BuffsUi.Percent,
            v => fellow.FellowManaThreshold = (int)v, Changed));
        left.AddChild(BuffsUi.Slider("Range", 5, 60, 1, fellow.AssistRange, BuffsUi.Metres, v => fellow.AssistRange = v, Changed));
        left.AddChild(BuffsUi.Level("Spell level", fellow.SpellsLevel, v => fellow.SpellsLevel = v, Changed));
        left.AddChild(Check("Answer requests told to me", requests.AnswerRequests, on => requests.AnswerRequests = on,
            "Fellows who tell you \"heal\", \"stam\", \"mana\" or \"buffs\" get it"));

        right.AddChild(MenuKit.Heading("Buddies"));
        right.AddChild(MenuKit.Check("Buff my buddies", b.EnableBuffBuddy, on => { b.EnableBuffBuddy = on; Changed(); }));
        right.AddChild(BuffsUi.NameList("Buddies", b.Buddies, v => b.Buddies = v, Changed, "player names, comma separated"));
        right.AddChild(BuffsUi.Level("Highest spell level", b.BuddySpellsLevel, v => b.BuddySpellsLevel = v, Changed));
        right.AddChild(BuffsUi.Slider("Buff them every", 5, 120, 5, b.BuddyRebuffInterval, BuffsUi.Minutes, v => b.BuddyRebuffInterval = (int)v, Changed));
        right.AddChild(BuffsUi.Slider("Range", 5, 60, 1, b.BuddyRange, BuffsUi.Metres, v => b.BuddyRange = v, Changed));
        right.AddChild(MenuKit.Button("Buff buddies now", () => _buddy.ForceBuddyBuff()).Also(x => x.SizeFlagsHorizontal = SizeFlags.ShrinkBegin));
        _buddyBuffs = new MenuTable(("", 34), ("Buff", 170), ("Spell", 0)) { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 170) };
        right.AddChild(_buddyBuffs);
        FillBuddyBuffs();
    }

    private void FillBuddyBuffs()
    {
        _spellCount = Host.BuffsSpellTable.Count;
        _knownCount = Host.Spellbook.Count;
        var b = _buddy.Settings;
        _buddyBuffs.Clear();
        var others = RebuffModule.OtherBuffFamilies(Host).Select(f => f.Name)
            .Concat(b.BuddyBuffs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var catalog = SpellCatalog.For(Host);
        foreach (var name in others)
        {
            string family = name;
            var check = new CheckBox { ButtonPressed = b.BuddyBuffs.Contains(family, StringComparer.OrdinalIgnoreCase), FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(22, 22) };
            check.Toggled += on =>
            {
                b.BuddyBuffs.RemoveAll(x => x.Equals(family, StringComparison.OrdinalIgnoreCase));
                if (on) b.BuddyBuffs.Add(family);
                Changed();
            };
            var best = catalog.Best(family, Host.Spellbook, b.BuddySpellsLevel, self: false);
            _buddyBuffs.Add(family, (check, null), (family, MenuKit.Ink), (best?.Name ?? "not known", best is null ? MenuKit.Disabled : MenuKit.Muted));
        }
        if (others.Count == 0) _buddyBuffs.Add(null, ("", null), ("None known", MenuKit.Muted));
    }

    public override void Refresh()
    {
        BuffsUi.EnsureSpellTable(Driver);
        if (Host.BuffsSpellTable.Count != _spellCount || Host.Spellbook.Count != _knownCount) FillBuddyBuffs();
    }
}
