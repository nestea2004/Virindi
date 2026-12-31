using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Combat;

/// <summary>
/// Development view of the combat UI with no login: the real HUD and <see cref="CombatController"/>
/// on an unconnected client whose spell book is filled from the dats (every spell of levels 1-7
/// in a handful of families), the spellbook open, the action bar bound and the power bar mid-charge.
/// User args: <c>--long-bar</c> (more spells than slots), <c>--casting</c> (magic stance, a cast
/// under way: casting bar and slot swipe, some slots short of mana, one spell not known),
/// <c>--cast-fail</c> (the same cast fizzles after a second), <c>--cast-ok</c> (it succeeds),
/// <c>--wand</c> (a wielded wand with a spell of its own, selected at the left end of the bar),
/// <c>--tooltip</c> (a spell card shown on screen, as hovering a slot shows it).
/// </summary>
public partial class CombatPreview : Node
{
    private readonly Main _main;

    public CombatPreview(Main main)
    {
        _main = main;
        Name = "CombatPreview";
    }

    public override void _Ready()
    {
        var backdrop = new CanvasLayer { Layer = -1 };
        var sky = new ColorRect { Color = new Color(0.20f, 0.27f, 0.33f) };
        sky.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        backdrop.AddChild(sky);
        AddChild(backdrop);

        var client = new GameClient();
        var data = SpellData.For(_main.Dats!);
        var known = PickSpells(data.Table);
        var bar = new uint[] { 27, 2, 6, 1230, 2187, 15 }.Where(known.Contains).ToArray();
        var args = OS.GetCmdlineUserArgs();
        bool longBar = args.Contains("--long-bar"); // dev: a bar with more spells than slots
        bool casting = args.Contains("--casting") || args.Contains("--cast-fail") || args.Contains("--cast-ok");
        if (longBar) bar = known.Take(30).ToArray();
        // A spell on the bar the character doesn't know (red slot), and a costly one (short of mana, blue).
        uint unknown = data.Table?.Spells.Values.FirstOrDefault(s => s.School == MagicSchool.War && s.Level == 7 && !known.Contains(s.Id))?.Id ?? 0;
        uint costly = known.Where(id => data.Spell(id) is { Level: >= 6 }).FirstOrDefault();
        if (casting)
        {
            bar = bar.Concat(new[] { costly, unknown }.Where(id => id != 0)).ToArray();
            client.Sheet.Self = 100;
            client.Sheet.VitalRanks[2] = 40;
            client.Sheet.VitalCurrent[2] = 40; // 40 / 140 mana: level VI-VII spells cost more
        }
        client.Spellbook.Reset(known, new[] { bar });

        client.Enchantments.Reset(SampleEnchantments(data.Table));

        var hud = new Hud.Hud(client) { BuffSpells = data };
        // A level 87 character 62% of the way to 88, for the XP bar.
        var rules = Virindi.Ui.Character.CharacterData.For(_main.Dats!).Rules;
        hud.XpRules = rules;
        client.Character.Level = 87;
        if (rules is not null) client.Character.TotalXp = (long)rules.Xp.Level[87] + (long)((rules.Xp.Level[88] - rules.Xp.Level[87]) * 0.62);
        AddChild(hud);
        var combat = new CombatController(client, () => 0x80001234, hud, _main.Dats);
        AddChild(combat);

        if (args.Contains("--wand")) // dev: a wielded wand with a spell of its own, selected
        {
            const uint me = 0x50000001;
            var wand = new WorldObject(0x80000030) { Name = "Wand of Flame", Type = ItemType.Caster, WielderId = me };
            wand.Details.SpellId = 85; // Flame Bolt VI
            client.Pretend(new WorldObject(me) { Name = "Tester", Type = ItemType.Creature }, wand);
        }
        combat.SetCombat(true, casting ? CombatMode.Magic : CombatMode.Melee);
        if (casting)
        {
            uint spell = bar.FirstOrDefault(id => data.Spell(id) is { Level: >= 3 }, bar[0]);
            combat.BeginCast(spell);
            hud.ActionBar.SetActive(Array.IndexOf(bar, spell));
            if (args.Contains("--cast-fail")) GetTree().CreateTimer(1.0).Timeout += () => combat.CastState.OnNotice("Your spell fizzled.");
            if (args.Contains("--cast-ok")) GetTree().CreateTimer(1.0).Timeout += () => combat.CastState.OnNotice($"You cast {data.Spell(spell)?.Name} on yourself");
        }
        if (args.Contains("--tooltip") && data.Spell(bar.FirstOrDefault(id => data.Spell(id) is { Level: >= 3 }, bar[0])) is { } shown)
        {
            var layer = new CanvasLayer { Layer = 20 };
            AddChild(layer);
            var card = SpellTooltip.Build(shown, data.Icon(shown.Id), Hud.ActionBar.KeyHintOf(0), SpellUsability.LowMana, "Click to select · right-click to take off the bar");
            card.Position = new Vector2(620, 520);
            layer.AddChild(card);
        }
        if (args.Contains("--wand")) hud.ActionBar.SelectedIndex = CasterSpell.Index;
        else if (longBar) hud.ActionBar.SelectedIndex = 20; // scrolls the slots to spells 10-21
        if (args.Contains("--press-1")) // dev: key 1 on the scrolled bar takes it back to the start
            GetTree().CreateTimer(1.5).Timeout += () => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Key1, Keycode = Key.Key1, Pressed = true });
        if (args.Contains("--saved-bars")) // dev: saves these bars, then loads them on a character knowing only low levels
        {
            combat.ToggleSavedBars();
            int now = Array.IndexOf(args, "--saved-bars");
            GetTree().CreateTimer(0.5).Timeout += () => combat.PreviewSavedBars(now + 1 < args.Length && args[now + 1] == "load"
                ? () => client.Spellbook.Reset(known.Where(id => data.Spell(id) is { Level: <= 3 }), new[] { new uint[] { known[0] } }) : null);
        }
        int shot = System.Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(3.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
        else if (!casting) combat.ToggleSpellbook();
        if (args.Contains("--delete-spell")) // dev: the question Delete Spell asks (nothing is connected)
            GetTree().CreateTimer(1).Timeout += () => { if (!combat.SpellbookVisible) combat.ToggleSpellbook(); combat.Spellbook.AskDelete(); };
        var power = combat.PowerBar;
        power.Height = AttackHeight.Medium;
        power.Power = 0.65f;
        power.Charging = true;
        hud.OnChat(new ChatLine(ChatMessageType.CombatSelf, "", new CombatNotice(CombatNoticeKind.YouHit, "Drudge Skulker", DamageType.Slash, 0.2, 17, Critical: true).Text));
        hud.OnChat(new ChatLine(ChatMessageType.CombatEnemy, "", new CombatNotice(CombatNoticeKind.YouWereHit, "Drudge Skulker", DamageType.Pierce, 0.05, 4, DamageLocation.UpperArm).Text));
    }

    /// <summary>
    /// What a buffed character might carry: a dozen self buffs with different times left (one about
    /// to run out, one surpassing a weaker one), two item spells, three debuffs and 5% vitae.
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

    /// <summary>Some spells from every school, levels 1-7, as a mid-level character might know.</summary>
    private static List<uint> PickSpells(SpellTable? table)
    {
        if (table is null) return new List<uint> { 1, 2, 27 };
        return table.Spells.Values
            .Where(s => s.School != MagicSchool.None && s.Level is >= 1 and <= 7)
            .GroupBy(s => s.School)
            .SelectMany(g => g.OrderBy(s => s.Id).Take(g.Key == MagicSchool.Void ? 20 : 60))
            .Select(s => s.Id)
            .ToList();
    }
}
