using AcClient.Core.Dat;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Character;
using Godot;

namespace Virindi.Ui.Character;

/// <summary>
/// Development view: the character window over a plain backdrop, filled with a made-up level 87
/// character (real skill names, icons and costs from the dats). After a second it feeds a
/// PrivateUpdateAttribute and PrivateUpdateSkill through <see cref="CharacterMessages.Apply"/>
/// to show live updates. Buttons print what they would send.
/// </summary>
public partial class CharacterPreview : Node
{
    private readonly DatCollection _dats;
    private CharacterStats _stats = null!;
    private CharacterRules? _rules;
    private double _time;
    private bool _updated;
    private CharacterWindowLayer _layer = null!;

    private readonly Main? _main;

    public CharacterPreview(DatCollection dats, Main? main = null)
    {
        _dats = dats;
        _main = main;
    }

    public override void _Ready()
    {
        var data = CharacterData.For(_dats);
        _rules = data.Rules;
        _stats = Sample(_rules);
        // "--dreamweave": a level 344 there, with luminance.
        if (OS.GetCmdlineUserArgs().Contains("--dreamweave"))
        {
            (_stats.LevelsGoOn, _stats.Level, _stats.TotalXp) = (true, 344, 600_303_541_190);
            _stats.SetPropertyInt(CharacterStats.PropPlayerKillerStatus, 2);
            _stats.SetPropertyInt64(CharacterStats.PropAvailableLuminance, 842_500);
            _stats.SetPropertyInt64(CharacterStats.PropMaximumLuminance, 1_500_000);
        }
        // "--endless": level 674 on Infinite Leaftide; "--endless-unknown": one whose total fits no known chart.
        if (OS.GetCmdlineUserArgs().Contains("--endless")) (_stats.Level, _stats.TotalXp) = (674, 68_201_048_151_680);
        if (OS.GetCmdlineUserArgs().Contains("--endless-unknown")) (_stats.Level, _stats.TotalXp) = (674, 5_000_000_000_000);

        var back = new CanvasLayer { Layer = 0 };
        var fill = new ColorRect { Color = new Color(0.13f, 0.16f, 0.20f) };
        fill.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        back.AddChild(fill);
        AddChild(back);

        _layer = new CharacterWindowLayer(_stats, data, CharacterCommands.Logging);
        _layer.Window.Ratings = () => [("Damage", 12), ("Damage resistance", 9), ("Critical damage", 5), ("Healing boost", 3)];
        AddChild(_layer);
        _layer.Window.Visible = true;

        // The equipment tab with sample items and a human model; the spellbook with a few spells.
        var model = Virindi.Ui.Inventory.InventoryPreview.SampleInventory();
        var inventory = new Virindi.Ui.Inventory.InventoryUi(model, new Virindi.Ui.Inventory.InventoryPreview.LocalActions(model), new Virindi.Ui.Inventory.ItemIcons(_dats));
        AddChild(inventory);
        inventory.Equipment.Models = _main?.Models;
        var me = new AcClient.Core.World.WorldObject(0x50000001) { Name = _stats.Name, SetupId = 0x02000001, MotionTableId = 0x09000001 };
        inventory.Equipment.Character = () => me;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        column.AddChild(inventory.Equipment);
        column.AddChild(new AffiliationView { Allegiance = () => SampleAllegiance, Fellowship = () => SampleFellowship });
        _layer.Window.AttachEquipment(column, inventory.Equipment.Refresh);
        _layer.Window.AttachVassals(new VassalsView { Allegiance = () => SampleAllegiance });
        var titles = new AcClient.Core.World.Social.TitleList(34, new List<uint> { 1, 34, 491, 761, 800, 894, 13 });
        _layer.Window.AttachTitles(() => titles, id => _dats.Titles?.Name(id) ?? $"Title {id}", id => GD.Print($"would set title {id}"));
        var spells = Virindi.Ui.Combat.SpellData.For(_dats);
        var book = new Virindi.Ui.Combat.SpellbookWindow(spells);
        book.Embed();
        var shown = spells.Table?.Spells.Keys.Take(600).ToList() ?? new List<uint>();
        if (OS.GetCmdlineUserArgs().Contains("--book-recalls") && spells.Table is { } table)
            shown.AddRange(table.Spells.Values.Where(s => s.IsRecall && !shown.Contains(s.Id)).OrderBy(s => s.Type != AcClient.Core.Dat.Spells.SpellType.PortalRecall).Take(40).Select(s => s.Id));
        if (OS.GetCmdlineUserArgs().Contains("--book-fellowship") && spells.Table is { } all)
            shown.AddRange(all.Spells.Values.Where(s => s.IsFellowship && !shown.Contains(s.Id)).Select(s => s.Id));
        book.SetSpells(shown);
        if (OS.GetCmdlineUserArgs().Contains("--book-recalls")) { book.SetRecallsOnly(true); book.SetSortByName(true); }
        if (OS.GetCmdlineUserArgs().Contains("--book-fellowship")) book.SetFellowshipOnly(true);
        if (OS.GetCmdlineUserArgs().Contains("--book-filter")) { book.SetSchool(AcClient.Core.Dat.Spells.MagicSchool.Creature); book.SetLevel(1); }
        _layer.Window.AttachSpellbook(book);
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--cards")) ShowCards(spells);
        int page = Array.IndexOf(args, "--page");
        if (page >= 0 && page + 1 < args.Length && Enum.TryParse<CharacterWindow.Page>(args[page + 1], true, out var p)) _layer.Window.ShowPage(p);
        _layer.Window.Burden = () => (4_500, 6_000);
        // "--society 345": a member with that standing.
        _layer.Window.Ribbons = () => 37;
        int society = Array.IndexOf(args, "--society");
        if (society >= 0 && society + 1 < args.Length && int.TryParse(args[society + 1], out int standing))
        {
            _stats.SetPropertyInt(AcClient.Core.World.Character.Society.FactionProperty, 1);
            _stats.SetPropertyInt(AcClient.Core.World.Character.Society.CelestialHandProperty, standing);
        }
        // "--shot file.png": save one frame after a moment and quit.
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(2.5).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
    }

    /// <summary>
    /// "--cards": the hover cards alone over the backdrop, as the layouts' test data shows them, for
    /// comparing with layouts/windows/hover_card and tooltip: an unseen item at (20, 20), a spell
    /// at (20, 140), the same spell held at (400, 140), the titled tooltip at (20, 440).
    /// </summary>
    private void ShowCards(Virindi.Ui.Combat.SpellData spells)
    {
        _layer.Window.Visible = false;
        var layer = new CanvasLayer { Layer = 30 };
        AddChild(layer);
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);

        var item = new Virindi.Ui.Inventory.ItemTooltipView { Position = new Vector2(20, 20) };
        root.AddChild(item);
        item.Show(new AcClient.Core.World.Appraisal.ItemTooltip("Item Name", AcClient.Core.World.Appraisal.ItemQuality.Common,
            new List<AcClient.Core.World.Appraisal.TooltipLine> { new("Item"), new("Value ?", "Burden ?", AcClient.Core.World.Appraisal.TooltipStyle.Dim) }, true));

        var spell = spells.Table?.Spells.Values.FirstOrDefault(s => s.Name == "Incantation of Deception Mastery Self")
            ?? spells.Table?.Spells.Values.FirstOrDefault(s => s.Level == 8);
        if (spell is not null)
        {
            var card = Virindi.Ui.Combat.SpellTooltip.Build(spell, spells.Icon(spell.Id));
            card.Position = new Vector2(20, 140);
            root.AddChild(card);
            var held = Virindi.Ui.Combat.SpellTooltip.Build(spell, spells.Icon(spell.Id), held: true);
            held.Position = new Vector2(400, 140);
            root.AddChild(held);
        }

        var tip = new PanelContainer { Position = new Vector2(20, 440), MouseFilter = Control.MouseFilterEnum.Ignore };
        tip.AddThemeStyleboxOverride("panel", HoverCard.TooltipBox());
        tip.AddChild(HoverCard.TooltipText("Main Pack Window"));
        root.AddChild(tip);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time > 1.5 && OS.GetCmdlineUserArgs().Contains("--character-scroll")) _layer.Window.ScrollSkills(10_000);
        if (_updated || _time < 1.0) return;
        _updated = true;

        // Live update: Strength +1 rank, Arcane Lore trained, credits down; as the server would send them.
        var str = _stats.Attribute(AttributeId.Strength);
        uint xp = _rules?.Xp.Attribute[(int)str.Ranks + 1] ?? str.XpSpent;
        Feed(CharacterMessages.PrivateUpdateAttribute, w => w.Write((byte)1).Write(1u).Write(str.Ranks + 1).Write(str.Start).Write(xp));
        Feed(CharacterMessages.PrivateUpdateSkill, w => w.Write((byte)1).Write(14u).Write((ushort)0).Write((ushort)1)
            .Write((uint)SkillTraining.Trained).Write(0u).Write(5u).Write(0u).Write(0.0));
        Feed(CharacterMessages.PrivateUpdatePropertyInt, w => w.Write((byte)1).Write(CharacterStats.PropAvailableSkillCredits).Write(_stats.SkillCredits - 4));
    }

    private void Feed(uint opcode, Action<PacketWriter> body)
    {
        var w = new PacketWriter();
        body(w);
        CharacterMessages.Apply(new GameMessage((Opcode)opcode, w.ToArray()), _stats);
    }

    // "--monarch": the player leads the allegiance (no patron).
    private static readonly bool AsMonarch = OS.GetCmdlineUserArgs().Contains("--monarch");

    // "--dreamweave": more experience passed up than the message can hold.
    private static AcClient.Core.World.Social.AllegianceMember Capped(AcClient.Core.World.Social.AllegianceMember m) =>
        OS.GetCmdlineUserArgs().Contains("--dreamweave") ? m with { XpTithed = uint.MaxValue } : m;

    private static readonly AcClient.Core.World.Social.Allegiance SampleAllegiance = new(
        "The Silver Thorn", AsMonarch ? 9u : 4u, 212, AsMonarch ? 211u : 9u,
        AsMonarch ? Member(0x50000001, "Lyssa Thornwake", 87, 9, true) : Member(0x50000010, "Aldren Vale", 275, 9, true),
        AsMonarch ? null : Member(0x50000011, "Kessa Moonwhisper", 186, 6, false),
        Capped(Member(0x50000001, "Lyssa Thornwake", 87, AsMonarch ? 9u : 4u, true)),
        new List<AcClient.Core.World.Social.AllegianceMember> { Capped(Member(0x50000020, "Bram", 41, 2, true)), Member(0x50000021, "Ilsa Fenwright", 63, 3, false), Member(0x50000022, "Corwin", 22, 1, true) });

    private static readonly AcClient.Core.World.Social.Fellowship SampleFellowship = new(
        "Crypt Runners", 0x50000030, true, true, false, false, new List<AcClient.Core.World.Social.Fellow>
        {
            new(0x50000030, "Doran Ashgrove", 92, new(310, 340), new(400, 400), new(120, 200), true),
            new(0x50000001, "Lyssa Thornwake", 87, new(140, 172), new(230, 302), new(92, 138), true),
            new(0x50000031, "Pip", 79, new(60, 250), new(200, 260), new(300, 310), true),
        });

    private static AcClient.Core.World.Social.AllegianceMember Member(uint guid, string name, uint level, uint rank, bool online) =>
        new(guid, name, level, rank, 2, 1, 120, 140, online, 0, 1_250_000);

    private static CharacterStats Sample(CharacterRules? rules)
    {
        var s = new CharacterStats
        {
            Name = "Lyssa Thornwake", Level = 87, Heritage = 3, Gender = 2, Deaths = 12,
            SkillCredits = 9, TotalSkillCredits = 61, UnassignedXp = 48_250_000,
        };
        uint A(int rank) => rules?.Xp.Attribute[rank] ?? 0;
        uint V(int rank) => rules?.Xp.Vital[rank] ?? 0;
        if (rules is not null)
            s.TotalXp = (long)rules.Xp.Level[87] + (long)((rules.Xp.Level[88] - rules.Xp.Level[87]) * 0.62);

        (AttributeId Id, uint Start, int Ranks)[] attributes =
        [
            (AttributeId.Strength, 60, 120), (AttributeId.Endurance, 40, 112), (AttributeId.Quickness, 10, 104),
            (AttributeId.Coordination, 100, 130), (AttributeId.Focus, 10, 95), (AttributeId.Self, 10, 88),
        ];
        foreach (var (id, start, ranks) in attributes) s.SetAttribute(id, (uint)ranks, start, A(ranks));
        // For the Info tab: birth, time played, deaths, enlightenment, chess and fishing, masteries, an augmentation and auras.
        foreach (var (key, value) in new (uint, int)[]
        {
            (AcClient.Core.World.Character.CharacterInfo.CreationTimestamp, 1797273779), (CharacterStats.PropAge, 127_324),
            (CharacterStats.PropDeaths, 12), (AcClient.Core.World.Character.CharacterInfo.Enlightenment, 5),
            (AcClient.Core.World.Character.CharacterInfo.ChessRank, 1400), (AcClient.Core.World.Character.CharacterInfo.FishingSkill, 0),
            (AcClient.Core.World.Character.CharacterInfo.MeleeMastery, 2), (AcClient.Core.World.Character.CharacterInfo.RangedMastery, 12),
            (231, 3), (333, 5), (334, 5), (339, 5),
        })
            s.SetPropertyInt(key, value);
        s.AttributeBonuses[AttributeId.Strength] = 20;
        s.SetVital(1, 96, 0, V(96), 140);
        s.SetVital(3, 150, 0, V(150), 230);
        s.SetVital(5, 40, 0, V(40), 92);

        var specialized = new uint[] { 6, 46, 24 };
        var trained = new uint[] { 7, 15, 22, 21, 33, 36, 23 };
        if (rules is null) return s;
        foreach (var info in rules.SkillTable.Skills.Values)
        {
            uint id = info.Id;
            if (specialized.Contains(id))
            {
                int ranks = id == 24 ? 226 : 140;
                s.SetSkill(id, (ushort)ranks, SkillTraining.Specialized, rules.Xp.SpecializedSkill[ranks], 10, 0, 0);
            }
            else if (trained.Contains(id))
            {
                int ranks = id switch { 7 => 120, 15 => 100, 33 => 80, _ => 40 };
                s.SetSkill(id, (ushort)ranks, SkillTraining.Trained, rules.Xp.TrainedSkill[ranks], 5, 0, 0);
            }
            else s.SetSkill(id, 0, SkillTraining.Untrained, 0, 0, 0, 0);
        }
        s.SkillBonuses[6] = 35;
        s.SkillBonuses[7] = -10;
        s.Loaded = true;
        return s;
    }
}
