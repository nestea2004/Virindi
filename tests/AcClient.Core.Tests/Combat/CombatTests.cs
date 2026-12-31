using AcClient.Core.Dat;
using AcClient.Core.Dat.Spells;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;
using AcClient.Core.World.Combat;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Combat;

/// <summary>Combat and magic game actions, as ACE reads them.</summary>
public class CombatActionTests
{
    /// <summary>The GameAction body: sequence, action type, then the action's own fields.</summary>
    private static PacketReader Body(GameMessage m, GameActionType expected, out uint sequence)
    {
        Assert.Equal(Opcode.GameAction, m.Opcode);
        var r = m.Reader();
        sequence = r.ReadUInt32();
        Assert.Equal((uint)expected, r.ReadUInt32());
        return r;
    }

    [Fact]
    public void MeleeAttackIsTargetHeightPower()
    {
        var r = Body(CombatMessages.MeleeAttack(7, 0x80001234, AttackHeight.Low, 0.75f), GameActionType.TargetedMeleeAttack, out uint seq);
        Assert.Equal(7u, seq);
        Assert.Equal(0x80001234u, r.ReadUInt32());
        Assert.Equal(3u, r.ReadUInt32());
        Assert.Equal(0.75f, r.ReadSingle());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void MissileAttackIsTargetHeightAccuracyAndClampsPower()
    {
        var r = Body(CombatMessages.MissileAttack(1, 0x80000001, AttackHeight.High, 1.5f), GameActionType.TargetedMissileAttack, out _);
        Assert.Equal(0x0Au, (uint)GameActionType.TargetedMissileAttack);
        Assert.Equal(0x80000001u, r.ReadUInt32());
        Assert.Equal(1u, r.ReadUInt32());
        Assert.Equal(1f, r.ReadSingle());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void CancelAttackHasNoBody()
    {
        var r = Body(CombatMessages.CancelAttack(2), GameActionType.CancelAttack, out _);
        Assert.Equal(0x01B7u, (uint)GameActionType.CancelAttack);
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void TargetedCastIsTargetThenSpell()
    {
        var r = Body(CombatMessages.CastTargeted(3, 0x80000042, 27), GameActionType.CastTargetedSpell, out _);
        Assert.Equal(0x004Au, (uint)GameActionType.CastTargetedSpell);
        Assert.Equal(0x80000042u, r.ReadUInt32());
        Assert.Equal(27u, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void UntargetedCastIsSpellOnly()
    {
        var r = Body(CombatMessages.CastUntargeted(4, 2), GameActionType.CastUntargetedSpell, out _);
        Assert.Equal(0x0048u, (uint)GameActionType.CastUntargetedSpell);
        Assert.Equal(2u, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void SpellFavoritesAreSpellPositionBar()
    {
        var add = Body(CombatMessages.AddSpellFavorite(5, 1234, 3, 0), GameActionType.AddSpellFavorite, out _);
        Assert.Equal(0x01E3u, (uint)GameActionType.AddSpellFavorite);
        Assert.Equal(1234u, add.ReadUInt32());
        Assert.Equal(3u, add.ReadUInt32());
        Assert.Equal(0u, add.ReadUInt32());
        Assert.Equal(0, add.Remaining);

        var remove = Body(CombatMessages.RemoveSpellFavorite(6, 1234, 2), GameActionType.RemoveSpellFavorite, out _);
        Assert.Equal(0x01E4u, (uint)GameActionType.RemoveSpellFavorite);
        Assert.Equal(1234u, remove.ReadUInt32());
        Assert.Equal(2u, remove.ReadUInt32());
        Assert.Equal(0, remove.Remaining);
    }

    [Fact]
    public void DeletingASpellIsSpellOnly()
    {
        var r = Body(CombatMessages.RemoveSpell(7, 1234), GameActionType.RemoveSpell, out _);
        Assert.Equal(0x01A8u, (uint)GameActionType.RemoveSpell);
        Assert.Equal(1234u, r.ReadUInt32());
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void StanceFollowsWieldedWeapon()
    {
        const uint me = 0x50000001;
        var sword = new WorldObject(1) { Type = ItemType.MeleeWeapon, WielderId = me };
        var bow = new WorldObject(2) { Type = ItemType.MissileWeapon, WielderId = me };
        var wand = new WorldObject(3) { Type = ItemType.Caster, WielderId = me };
        var packedBow = new WorldObject(4) { Type = ItemType.MissileWeapon, ContainerId = me };

        Assert.Equal(CombatMode.Melee, CombatStance.ForEquipment(new[] { sword, packedBow }, me));
        Assert.Equal(CombatMode.Missile, CombatStance.ForEquipment(new[] { bow }, me));
        Assert.Equal(CombatMode.Magic, CombatStance.ForEquipment(new[] { wand }, me));
        Assert.Equal(CombatMode.Melee, CombatStance.ForEquipment(Array.Empty<WorldObject>(), me));
    }

    [Fact]
    public void ArrowsWithoutABowFightUnarmed()
    {
        const uint me = 0x50000001;
        var arrows = new WorldObject(5) { Type = ItemType.MissileWeapon, WielderId = me };
        arrows.Details.CurrentWieldedLocation = AcClient.Core.World.Inventory.EquipMask.MissileAmmo;
        var looseArrows = new WorldObject(6) { Type = ItemType.MissileWeapon, WielderId = me };
        looseArrows.Details.ValidLocations = AcClient.Core.World.Inventory.EquipMask.MissileAmmo;
        var bow = new WorldObject(7) { Type = ItemType.MissileWeapon, WielderId = me };
        bow.Details.CurrentWieldedLocation = AcClient.Core.World.Inventory.EquipMask.MissileWeapon;

        Assert.Equal(CombatMode.Melee, CombatStance.ForEquipment(new[] { arrows }, me));
        Assert.Equal(CombatMode.Melee, CombatStance.ForEquipment(new[] { looseArrows }, me));
        Assert.Equal(CombatMode.Missile, CombatStance.ForEquipment(new[] { arrows, bow }, me));
    }
}

/// <summary>Combat game events as ACE writes them, and the chat lines they become.</summary>
public class CombatEventTests
{
    private static CombatNotice Read(GameEventType type, PacketWriter body)
    {
        var r = new PacketReader(body.ToArray());
        var notice = CombatMessages.ReadNotice(type, ref r);
        Assert.NotNull(notice);
        Assert.Equal(0, r.Remaining);
        return notice!;
    }

    [Fact]
    public void AttackerNotification()
    {
        // defender name, damage type, percent (double), damage, critical, attack conditions (ulong)
        var w = new PacketWriter().WriteString16L("Drudge Skulker").Write(0x1u).Write(0.25).Write(17u).Write(1u).Write(0UL);
        var n = Read(GameEventType.AttackerNotification, w);
        Assert.Equal(CombatNoticeKind.YouHit, n.Kind);
        Assert.Equal("Drudge Skulker", n.Name);
        Assert.Equal(DamageType.Slash, n.DamageType);
        Assert.Equal(17u, n.Damage);
        Assert.True(n.Critical);
        Assert.Equal("Critical hit! You slash Drudge Skulker for 17 points of slashing damage!", n.Text);
        Assert.Equal(ChatMessageType.CombatSelf, n.ToChatLine().Type);
    }

    [Fact]
    public void DefenderNotification()
    {
        // attacker, damage type, percent, damage, location, critical, conditions, then alignment (already aligned)
        var w = new PacketWriter().WriteString16L("Banderling").Write(0x4u).Write(0.1).Write(1u).Write(6u).Write(0u).Write(0UL);
        var n = Read(GameEventType.DefenderNotification, w);
        Assert.Equal(CombatNoticeKind.YouWereHit, n.Kind);
        Assert.Equal(DamageLocation.UpperLeg, n.Location);
        Assert.Equal("Banderling smashes your upper leg for 1 point of bludgeoning damage!", n.Text);
        Assert.Equal(ChatMessageType.CombatEnemy, n.ChatType);
    }

    [Fact]
    public void EvasionsAndDeaths()
    {
        Assert.Equal("Mosswart evaded your attack.", Read(GameEventType.EvasionAttackerNotification, new PacketWriter().WriteString16L("Mosswart")).Text);
        Assert.Equal("You evaded Mosswart!", Read(GameEventType.EvasionDefenderNotification, new PacketWriter().WriteString16L("Mosswart")).Text);
        var kill = Read(GameEventType.KillerNotification, new PacketWriter().WriteString16L("You killed the Mosswart!"));
        Assert.Equal(CombatNoticeKind.YouKilled, kill.Kind);
        Assert.Equal("You killed the Mosswart!", kill.Text);
        Assert.Equal(CombatNoticeKind.YouDied, Read(GameEventType.VictimNotification, new PacketWriter().WriteString16L("You died.")).Kind);
    }

    [Fact]
    public void OtherEventsAreNotNotices()
    {
        var r = new PacketReader(new byte[4]);
        Assert.Null(CombatMessages.ReadNotice(GameEventType.AttackDone, ref r));
    }

    [Fact]
    public void MagicUpdateSpellIsUshortSpellAndLayer()
    {
        var r = new PacketReader(new PacketWriter().Write((ushort)1234).Write((ushort)0).ToArray());
        Assert.Equal(1234u, CombatMessages.ReadSpellId(ref r));
        Assert.Equal(0, r.Remaining);
        Assert.Equal(0x02C1u, (uint)GameEventType.MagicUpdateSpell);
        Assert.Equal(0x01A8u, (uint)GameEventType.MagicRemoveSpell);
    }
}

/// <summary>The spell book and bars inside a hand-built PlayerDescription laid out as ACE writes it.</summary>
public class PlayerDescriptionSpellTests
{
    internal static byte[] BuildPlayerDescription(bool withEnchantments = true)
    {
        var w = new PacketWriter();
        w.Write(0x01u | 0x02u | 0x10u | 0x20u); // tables: int, bool, string, position
        w.Write(1u);                             // weenie type
        w.Write((ushort)2).Write((ushort)64);    // int table
        w.Write(25u).Write(42);                  //   level 42
        w.Write(188u).Write(1);                  //   heritage
        w.Write((ushort)1).Write((ushort)32);    // bool table
        w.Write(1u).Write(1u);
        w.Write((ushort)1).Write((ushort)32);    // string table
        w.Write(1u).WriteString16L("Tester");
        w.Write((ushort)1).Write((ushort)16);    // position table: last outside death
        w.Write(14u).Write(0xA9B4001Bu).Write(1f).Write(2f).Write(3f).Write(1f).Write(0f).Write(0f).Write(0f);

        uint vectors = 0x1 | 0x2 | 0x100 | (withEnchantments ? 0x200u : 0);
        w.Write(vectors).Write(1u);
        w.Write(0x1FFu); // all attributes and vitals
        for (int i = 0; i < 6; i++) w.Write(10u).Write(50u).Write(0u);
        for (int i = 0; i < 3; i++) w.Write(5u).Write(0u).Write(0u).Write(60u);

        w.Write((ushort)2).Write((ushort)32); // skills
        for (uint skill = 1; skill <= 2; skill++)
            w.Write(skill).Write((ushort)3).Write((ushort)1).Write(2u).Write(100u).Write(10u).Write(0u).Write(0d);

        w.Write((ushort)3).Write((ushort)64); // spell book
        foreach (uint spell in new uint[] { 1, 27, 1234 }) w.Write(spell).Write(2f);

        if (withEnchantments)
        {
            w.Write(0x1u | 0x2u | 0x4u); // multiplicative, additive, vitae
            w.Write(1); Enchantment(w, 2, hasSet: false);
            w.Write(1); Enchantment(w, 5, hasSet: true);
            Enchantment(w, 666, hasSet: false); // vitae (single)
        }

        w.Write(0x1u | 0x8u | 0x20u | 0x40u | 0x400u); // options: shortcut, components, filters, options 2, 8 spell lists
        w.Write(0x1234u);                       // options 1
        w.Write(1).Write(0u).Write(0x80000010u).Write((ushort)0).Write((ushort)0); // one shortcut
        w.Write(2).Write(27u).Write(1u);        // bar 0
        w.Write(1).Write(1234u);                // bar 1
        for (int i = 2; i < 8; i++) w.Write(0);
        w.Write((ushort)2).Write((ushort)256).Write(691u).Write(10).Write(20631u).Write(500); // components to keep
        w.Write(0x3FFFu);                       // spellbook filters
        w.Write(0x10000u);                      // options 2: Use Fast Missiles
        w.Write(0u).Write(0u);                  // inventory, equipped
        return w.ToArray();
    }

    private static void Enchantment(PacketWriter w, ushort spell, bool hasSet)
    {
        w.Write(spell).Write((ushort)1).Write((ushort)7).Write((ushort)(hasSet ? 1 : 0));
        w.Write(100u).Write(0d).Write(3600d).Write(0x50000001u).Write(0f).Write(0f).Write(0d);
        w.Write(0u).Write(0u).Write(1.1f);
        if (hasSet) w.Write(99u);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsSpellBookAndBars(bool withEnchantments)
    {
        var r = new PacketReader(BuildPlayerDescription(withEnchantments));
        var snapshot = PlayerDescriptionSpells.Read(ref r);

        Assert.Equal(new uint[] { 1, 27, 1234 }, snapshot.Known);
        Assert.Equal(8, snapshot.Bars.Count);
        Assert.Equal(new uint[] { 27, 1 }, snapshot.Bars[0]);
        Assert.Equal(new uint[] { 1234 }, snapshot.Bars[1]);
        Assert.All(snapshot.Bars.Skip(2), bar => Assert.Empty(bar));
        Assert.Equal(new Dictionary<uint, int> { [691] = 10, [20631] = 500 }, snapshot.DesiredComponents);
        Assert.Equal(0x3FFFu, r.ReadUInt32()); // left exactly at the spellbook filters
        Assert.Equal(withEnchantments ? new ushort[] { 2, 5, 666 } : Array.Empty<ushort>(), snapshot.Enchantments.Select(e => e.SpellId));
        if (withEnchantments) Assert.Equal(99u, snapshot.Enchantments[1].SpellSet);
        Assert.Equal(new[] { new Shortcuts.Entry(0, 0x80000010u, 0, 0) }, snapshot.Shortcuts);
        Assert.Equal(0x1234u, snapshot.CharacterOptions1);
        Assert.Equal(0x10000u, snapshot.CharacterOptions2);
        Assert.Equal((0xA9B4001Bu, new System.Numerics.Vector3(1, 2, 3)), (snapshot.LastOutsideDeath!.Value.Cell, snapshot.LastOutsideDeath.Value.Local));
    }

    [Fact]
    public void SheetReaderStillReadsTheSameEvent()
    {
        var r = new PacketReader(BuildPlayerDescription());
        var sheet = new CharacterSheet();
        WorldMessages.ReadPlayerDescription(ref r, sheet);
        Assert.Equal("Tester", sheet.Name);
        Assert.Equal(42, sheet.Level);
        Assert.Equal(60u, sheet.VitalCurrent[0]);
    }

    [Fact]
    public void SpellbookBarsShiftLikeTheServer()
    {
        var book = new Spellbook();
        book.Reset(new uint[] { 1, 2, 3 }, new[] { new uint[] { 1, 2 } });
        Assert.Equal(1, book.PlaceOnBar(0, 1, 3));
        Assert.Equal(new uint[] { 1, 3, 2 }, book.Bar(0));
        Assert.Equal(2, book.PlaceOnBar(0, 9, 1)); // moved to the end
        Assert.Equal(new uint[] { 3, 2, 1 }, book.Bar(0));
        Assert.True(book.Forget(2));
        Assert.Equal(new uint[] { 3, 1 }, book.Bar(0));
        Assert.True(book.Learn(99));
        Assert.False(book.Learn(99));
        Assert.Equal(new uint[] { 1, 3, 99 }, book.Known);
    }
}

/// <summary>The spell table from the real portal dat (skipped when the dats are absent).</summary>
public class SpellTableTests
{
    private static readonly string Portal = TestDats.File("client_portal.dat");
    private readonly ITestOutputHelper _out;

    public SpellTableTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Recalls_are_the_spells_that_take_you_somewhere()
    {
        if (!File.Exists(Portal)) return;
        using var dat = new DatDatabase(Portal);
        var table = SpellTable.Load(dat)!;
        SpellInfo Named(string name) => table.Spells.Values.First(s => s.Name == name);
        foreach (string name in new[] { "Lifestone Recall", "Lifestone Sending", "Portal Recall", "Primary Portal Recall", "Aerlinthe Recall" })
            Assert.True(Named(name).IsRecall, name);
        foreach (string name in new[] { "Lifestone Tie", "Summon Primary Portal I", "Strength Self I", "Heal Self I" })
            Assert.False(Named(name).IsRecall, name);
    }

    [Fact]
    public void Fellowship_spells_are_known_by_their_flag_or_type()
    {
        if (!File.Exists(Portal)) return;
        using var dat = new DatDatabase(Portal);
        var table = SpellTable.Load(dat)!;
        SpellInfo Named(string name) => table.Spells.Values.First(s => s.Name == name);
        // Lesser Corrosive Ward has only the type, Inferno Ward only the flag.
        foreach (string name in new[] { "Fellowship Heal I", "Lesser Corrosive Ward", "Inferno Ward", "Call of Leadership V" })
        {
            Assert.True(Named(name).IsFellowship, name);
            Assert.Equal("Fellowship", SpellText.Targets(Named(name)));
        }
        foreach (string name in new[] { "Strength Self I", "Strength Other I", "Portal Recall", "Flame Bolt I" })
            Assert.False(Named(name).IsFellowship, name);
        Assert.Equal("Self", SpellText.Targets(Named("Strength Self I")));
        // The level IX ones a server adds (Tethana's), where this dat has them.
        Assert.All(table.Spells.Values.Where(s => s.Level == 9 && s.Name.StartsWith("Fellowship ")), s => Assert.True(s.IsFellowship, s.Name));
    }

    [Fact]
    public void ParsesEverySpell()
    {
        if (!File.Exists(Portal)) return;
        using var dat = new DatDatabase(Portal);
        var table = SpellTable.Load(dat);
        Assert.NotNull(table);
        _out.WriteLine($"{table!.Count} spells");
        foreach (uint id in new uint[] { 1, 2, 27, 157, 1234, 2000 })
            if (table.Get(id) is { } s) _out.WriteLine($"{id}: {s.Name} | {s.School} L{s.Level} mana {s.BaseMana} icon 0x{s.IconId:X8} target 0x{s.TargetMask:X} flags {s.Flags}");

        Assert.True(table.Count > 5000, $"only {table.Count} spells");
        Assert.Equal("Strength Other I", table.Get(1)!.Name);
        Assert.Equal("Strength Self I", table.Get(2)!.Name);
        Assert.Equal("Flame Bolt I", table.Get(27)!.Name);
        Assert.Equal(MagicSchool.War, table.Get(27)!.School);
        Assert.Equal(MagicSchool.Creature, table.Get(1)!.School);
        Assert.Equal(1, table.Get(1)!.Level);
        Assert.False(table.Get(1)!.IsUntargeted);
        Assert.False(table.Get(2)!.IsUntargeted); // a Self buff is cast at yourself, not untargeted
        Assert.True(table.Get(2)!.IsSelf);
        Assert.False(table.Get(1)!.IsSelf);
        Assert.True(table.Get(2645)!.IsUntargeted); // Portal Recall
        Assert.True(table.Get(1177)!.IsSelf);       // Revitalize Self I
        Assert.All(table.Spells.Values.Take(500), s => Assert.Equal(0x06u, s.IconId >> 24));

        var bySchool = table.Spells.Values.GroupBy(s => s.School).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (school, count) in bySchool) _out.WriteLine($"{school}: {count}");
        foreach (var school in new[] { MagicSchool.War, MagicSchool.Life, MagicSchool.Item, MagicSchool.Creature, MagicSchool.Void })
            Assert.True(bySchool.GetValueOrDefault(school) > 0, $"no {school} spells");

        var levels = table.Spells.Values.Where(s => s.School != MagicSchool.None).GroupBy(s => s.Level).OrderBy(g => g.Key);
        _out.WriteLine(string.Join(", ", levels.Select(g => $"L{g.Key}: {g.Count()}")));
    }
}
