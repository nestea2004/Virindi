using AcClient.Core.Dat.Spells;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using Godot;
using Virindi.Ui.Combat;

namespace Virindi.Ui.Hud;

/// <summary>
/// Development view of the unit frames and buff bar with sample data, no login: run with
/// "-- --frames-preview". Left: the player frame in each bar-text style (one at low health and
/// in combat, pulsing), then target frames for each reaction. Right: the buff bar at the default
/// size, a small one without item spells, and the hover cards for a buff, a debuff and vitae.
/// Add "--buffs-compact" for the condensed forms instead: collapsed sections with their "+N"
/// card, compact timers, and a bar shrunk by simulated mouse-wheel clicks over its icons (the
/// resulting size is printed).
/// </summary>
public partial class FramesPreview : Node
{
    private readonly Main _main;

    public FramesPreview(Main main)
    {
        _main = main;
        Name = "FramesPreview";
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);
        var sky = new ColorRect { Color = new Color(0.20f, 0.27f, 0.33f), MouseFilter = Control.MouseFilterEnum.Ignore };
        sky.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(sky);

        // ---- player frames, one per text style
        var sheet = new Vital[] { new(812, 1000), new(1450, 1600), new(390, 820) };
        var low = new Vital[] { new(180, 1000), new(620, 1600), new(95, 820) };
        float y = 16;
        foreach (var (mode, vitals, combat) in new[]
                 {
                     (BarTextSetting.Value, sheet, false), (BarTextSetting.Both, low, true),
                     (BarTextSetting.Percent, sheet, false), (BarTextSetting.None, sheet, true),
                 })
        {
            var player = new UnitFrame(270, Palette.Health, Palette.Stamina, Palette.Mana) { TextMode = mode, Position = new Vector2(16, y) };
            player.SetUnitName("Asheron's Heir");
            player.SetBadge("87");
            for (int i = 0; i < 3; i++) player.SetBar(i, vitals[i]);
            player.SetCombat(combat);
            root.AddChild(player);
            root.AddChild(Caption($"{mode}{(combat ? ", combat" : "")}{(vitals == low ? ", low health" : "")}", new Vector2(296, y + 44)));
            y += 116;
        }

        // ---- target frames, one per reaction
        var targets = new (WorldObject Target, bool Fellow, float? Health, int Level, string Hint)[]
        {
            (Make(0x80000101, "Drudge Skulker", ItemType.Creature, ObjectDescriptionFlags.Attackable), false, 0.64f, 12, ""),
            (Make(0x80000102, "Town Crier", ItemType.Creature, ObjectDescriptionFlags.Stuck), false, null, 0, ""),
            (Make(0x80000103, "Jeweler Ilyana", ItemType.Creature, ObjectDescriptionFlags.Vendor | ObjectDescriptionFlags.Stuck), false, null, 0, "R: Trade"),
            (Make(0x50000002, "Lady Kestrel", ItemType.Creature, ObjectDescriptionFlags.Player | ObjectDescriptionFlags.Attackable), false, 1f, 126, ""),
            (Make(0x50000003, "Grimtooth", ItemType.Creature, ObjectDescriptionFlags.Player | ObjectDescriptionFlags.PlayerKiller | ObjectDescriptionFlags.Attackable), false, 0.22f, 0, ""),
            (Make(0x50000004, "Brother Aldo", ItemType.Creature, ObjectDescriptionFlags.Player | ObjectDescriptionFlags.Attackable), true, 0.91f, 64, ""),
            (Make(0x7A9B4001, "Door", ItemType.Misc, ObjectDescriptionFlags.Door | ObjectDescriptionFlags.Openable), false, null, 0, "Closed  -  R: Open"),
        };
        float tx = 500, ty = 16;
        foreach (var (target, fellow, health, level, hint) in targets)
        {
            var frame = new UnitFrame(240, Palette.Health) { TextMode = BarTextSetting.Value, Position = new Vector2(tx, ty) };
            frame.ShowObject(target, fellow);
            if (health is { } h) frame.SetBarFraction(0, h);
            if (level > 0) frame.SetLevel(level);
            frame.SetHint(hint);
            root.AddChild(frame);
            ty += 100;
        }

        // ---- buff bars
        var data = SpellData.For(_main.Dats!);
        var registry = new EnchantmentRegistry();
        registry.Reset(SampleEnchantments(data.Table));
        var (buffList, debuffList) = BuffList.Group(registry.Snapshot());
        var cards = new List<Func<Control>>();
        if (OS.GetCmdlineUserArgs().Contains("--buffs-compact"))
        {
            var collapsed = new BuffBar(registry) { Spells = data, IconSize = BuffBar.DefaultIconSize, ShowItemSpells = true, Position = new Vector2(1584, 16) };
            collapsed.Buffs.Collapsed = collapsed.Debuffs.Collapsed = true;
            collapsed.Buffs.PerRow = 8;
            root.AddChild(collapsed);
            root.AddChild(Caption("Collapsed (arrow tabs), 8 per row: item spells and the rest in \"+N\"", new Vector2(1060, 126)));

            var wheeled = new BuffBar(registry) { Spells = data, IconSize = 28, ShowItemSpells = true, Position = new Vector2(1584, 156) };
            wheeled.Buffs.CompactTimers = wheeled.Debuffs.CompactTimers = true;
            wheeled.Buffs.PerRow = wheeled.Debuffs.PerRow = 16;
            root.AddChild(wheeled);
            root.AddChild(Caption("Compact timers, 16 per row, 28 px less 4 wheel clicks", new Vector2(1160, 226)));
            WheelAt(wheeled, clicks: 4);

            var tiny = new BuffBar(registry) { Spells = data, IconSize = 16, ShowItemSpells = true, Position = new Vector2(1584, 256) };
            tiny.Buffs.CompactTimers = tiny.Debuffs.CompactTimers = true;
            tiny.Buffs.PerRow = 6;
            tiny.Buffs.Collapsed = true;
            root.AddChild(tiny);
            root.AddChild(Caption("16 px, compact, buffs collapsed to 6", new Vector2(1300, 306)));

            var (_, folded) = BuffList.Fold(buffList, 8);
            cards.Add(() => BuffTooltip.BuildFolded(folded, false, b => b.Top.Remaining, data));
        }
        else
        {
            var buffs = new BuffBar(registry) { Spells = data, IconSize = BuffBar.DefaultIconSize, ShowItemSpells = true, Position = new Vector2(1584, 16) };
            root.AddChild(buffs);
            root.AddChild(Caption("Buff bar, 32 px, item spells shown (bronze edges)", new Vector2(1160, 200)));

            var small = new BuffBar(registry) { Spells = data, IconSize = 24, ShowItemSpells = false, Position = new Vector2(1584, 230) };
            root.AddChild(small);
            root.AddChild(Caption("24 px, item spells hidden (vitae stays)", new Vector2(1250, 340)));
        }

        // ---- hover cards, built directly (a real one needs the mouse)
        float cx = 780, cy = 380;
        if (buffList.FirstOrDefault(b => b.Surpassed.Count > 0) is { } surpassing) cards.Add(() => BuffTooltip.Build(surpassing, surpassing.Top.Remaining, false, data));
        if (debuffList.FirstOrDefault(b => !b.Spell.IsVitae) is { } debuff) cards.Add(() => BuffTooltip.Build(debuff, debuff.Top.Remaining, true, data));
        if (debuffList.FirstOrDefault(b => b.Spell.IsVitae) is { } vitae) cards.Add(() => BuffTooltip.Build(vitae, vitae.Top.Remaining, true, data));
        if (buffList.FirstOrDefault(b => b.Spell.IsItemSpell) is { } item) cards.Add(() => BuffTooltip.Build(item, item.Top.Remaining, false, data));
        foreach (var card in cards.Take(4))
        {
            var panel = new PanelContainer { Position = new Vector2(cx, cy) };
            panel.AddThemeStyleboxOverride("panel", BuffTooltip.Panel());
            panel.AddChild(card());
            root.AddChild(panel);
            cx += 330;
            if (cx > 1300) { cx = 780; cy += 230; }
        }
    }

    /// <summary>Sends wheel-down clicks over the bar's first buff icon once it has laid itself out, as a player would.</summary>
    private void WheelAt(BuffBar bar, int clicks)
    {
        GetTree().CreateTimer(1.0).Timeout += () =>
        {
            var at = bar.GetGlobalTransformWithCanvas().Origin + new Vector2(-bar.IconSize / 2f - 4, bar.IconSize / 2f);
            for (int i = 0; i < clicks; i++)
                foreach (bool pressed in new[] { true, false })
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = pressed, Position = at, GlobalPosition = at });
            GetTree().CreateTimer(0.5).Timeout += () => GD.Print($"FramesPreview: wheeled bar is {bar.IconSize} px (buffs), {bar.Debuffs.IconSize} px (debuffs)");
        };
    }

    private static WorldObject Make(uint guid, string name, ItemType type, ObjectDescriptionFlags flags) =>
        new(guid) { Name = name, Type = type, DescriptionFlags = flags };

    private static Label Caption(string text, Vector2 at)
    {
        var label = new Label { Text = text, Position = at, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", 13);
        label.AddThemeColorOverride("font_color", Palette.TextDim);
        return label;
    }

    /// <summary>
    /// What a buffed character might carry (as CombatPreview's sample): a dozen self buffs with
    /// different times left (one about to run out, one surpassing a weaker one), two item spells,
    /// three debuffs and 5% vitae.
    /// </summary>
    private static List<Enchantment> SampleEnchantments(SpellTable? table)
    {
        var list = new List<Enchantment>();
        if (table is null) return list;
        var enchantments = table.Spells.Values.Where(s => s.Type == SpellType.Enchantment && s.Category != 0 && s.Id < 0x8000).ToList();
        var buffs = enchantments.Where(s => s.IsBeneficial && s.Level == 6 && s.Name.Contains(" Self"))
            .GroupBy(s => s.Category).Select(g => g.First()).Take(12).ToList();
        double[] left = { 2640, 2580, 1790, 1500, 1310, 960, 740, 420, 300, 95, 40, 11 };
        for (int i = 0; i < buffs.Count; i++)
            list.Add(Sample(buffs[i], 1, 3600 - left[i], 3600, beneficial: true));
        if (buffs.Count > 0 && enchantments.FirstOrDefault(s => s.IsBeneficial && s.Category == buffs[0].Category && s.Level == 3) is { } weaker)
            list.Add(Sample(weaker, 2, 200, 1800, beneficial: true));
        foreach (var item in enchantments.Where(s => s.IsBeneficial && s.Level == 5 && s.Name.Contains("Self")).Skip(40).GroupBy(s => s.Category).Select(g => g.First()).Take(2))
            list.Add(Sample(item, 1, 0, -1, beneficial: true));
        double[] bad = { 47, 120, 600 };
        var debuffs = enchantments.Where(s => !s.IsBeneficial && s.Level == 5 && s.Name.Contains("Other")).GroupBy(s => s.Category).Select(g => g.First()).Take(3).ToList();
        for (int i = 0; i < debuffs.Count; i++) list.Add(Sample(debuffs[i], 1, 120, 120 + bad[i], beneficial: false));
        list.Add(new Enchantment(Enchantment.VitaeSpell, 0, 204, 0, 0, -1, 0, 0, 0, 0.95f, 0));
        return list;
    }

    private static Enchantment Sample(SpellInfo s, ushort layer, double elapsed, double duration, bool beneficial) =>
        new((ushort)s.Id, layer, (ushort)s.Category, s.Power, -elapsed, duration, 0x80001234, beneficial ? Enchantment.BeneficialFlag : 0, 0, 10, 0);
}
