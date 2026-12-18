using AcClient.Core.Net;
using AcClient.Core.World.Combat;
using Xunit;

namespace AcClient.Core.Tests.Combat;

/// <summary>The enchantment registry fed by ACE's Magic* events, and how the buff bar groups it.</summary>
public class EnchantmentTests
{
    private double _now;

    private static byte[] Write(ushort spell, ushort layer, ushort category, uint power, double start, double duration, bool good, float value = 0)
    {
        var w = new PacketWriter();
        Write(w, spell, layer, category, power, start, duration, good, value);
        return w.ToArray();
    }

    private static void Write(PacketWriter w, ushort spell, ushort layer, ushort category, uint power, double start, double duration, bool good, float value = 0)
    {
        w.Write(spell).Write(layer).Write(category).Write((ushort)0);
        w.Write(power).Write(start).Write(duration).Write(0x50000001u).Write(0f).Write(0f).Write(0d);
        w.Write(good ? Enchantment.BeneficialFlag | 0x1u : 0x1u).Write(1u).Write(value);
    }

    private EnchantmentRegistry Registry() => new(() => _now);

    [Fact]
    public void UpdateCountsDownFromTheTimeLeftWhenSent()
    {
        var reg = Registry();
        var r = new PacketReader(Write(2, 1, 7, 100, -600, 1800, good: true));
        Assert.True(reg.TryHandle(EnchantmentRegistry.UpdateEvent, ref r));
        Assert.Equal(0, r.Remaining);
        Assert.Equal(1200, reg.Snapshot().Single().Remaining, 3);
        _now = 200;
        Assert.Equal(1000, reg.Snapshot().Single().Remaining, 3);
        _now = 1300;
        Assert.Empty(reg.Snapshot()); // ran out before the server said so
    }

    [Fact]
    public void RemoveDispelAndPurgeBad()
    {
        var reg = Registry();
        var w = new PacketWriter();
        w.Write(4);
        Write(w, 2, 1, 7, 100, 0, 1800, good: true);
        Write(w, 3, 1, 8, 100, 0, 1800, good: false);
        Write(w, 4, 1, 9, 100, 0, -1, good: false);   // from an item: survives purges
        Write(w, 5, 1, 10, 100, 0, 1800, good: false);
        var r = new PacketReader(w.ToArray());
        reg.TryHandle(EnchantmentRegistry.UpdateManyEvent, ref r);
        Assert.Equal(4, reg.Count);

        var remove = new PacketWriter(); remove.Write((ushort)5).Write((ushort)1);
        r = new PacketReader(remove.ToArray());
        reg.TryHandle(EnchantmentRegistry.DispelEvent, ref r);
        Assert.Equal(3, reg.Count);

        r = new PacketReader(Array.Empty<byte>());
        reg.TryHandle(EnchantmentRegistry.PurgeBadEvent, ref r);
        Assert.Equal(new ushort[] { 2, 4 }, reg.Snapshot().Select(a => a.Spell.SpellId));

        reg.TryHandle(EnchantmentRegistry.PurgeEvent, ref r);
        Assert.Equal(new ushort[] { 4 }, reg.Snapshot().Select(a => a.Spell.SpellId));
    }

    [Fact]
    public void GroupsByCategoryWithTheStrongestOnTop()
    {
        var reg = Registry();
        foreach (var bytes in new[]
        {
            Write(10, 1, 7, 150, 0, 1800, good: true),
            Write(11, 1, 7, 300, 0, 3600, good: true),   // same kind, stronger
            Write(12, 1, 8, 100, 0, -1, good: true),     // item spell, listed after timed buffs
            Write(13, 1, 9, 100, 0, 600, good: true),
            Write(Enchantment.VitaeSpell, 0, 204, 0, 0, 3600, good: false, value: 0.9f),
            Write(14, 1, 20, 100, 0, 60, good: false),
            Write(0x8001, 1, 0, 0, 0, 30, good: false),  // a cooldown: not shown
        })
        {
            var r = new PacketReader(bytes);
            reg.TryHandle(EnchantmentRegistry.UpdateEvent, ref r);
        }
        var (buffs, debuffs) = BuffList.Group(reg.Snapshot());
        Assert.Equal(new ushort[] { 11, 13, 12 }, buffs.Select(b => b.Spell.SpellId));
        Assert.Equal(new ushort[] { 10 }, buffs[0].Surpassed.Select(s => s.Spell.SpellId));
        Assert.Equal(new ushort[] { Enchantment.VitaeSpell, 14 }, debuffs.Select(b => b.Spell.SpellId)); // vitae first
        Assert.True(double.IsPositiveInfinity(debuffs[0].Top.Remaining)); // vitae never times out
    }

    [Theory]
    [InlineData(44.2, "45s", "45 seconds remaining")]
    [InlineData(61, "2m", "2 minutes remaining")]
    [InlineData(3600, "1h", "1 hour remaining")]
    [InlineData(5400, "2h", "1 hour 30 min remaining")]
    public void TimeText(double seconds, string shortText, string longText)
    {
        Assert.Equal(shortText, BuffList.ShortTime(seconds));
        Assert.Equal(longText, BuffList.LongTime(seconds));
    }

    [Fact]
    public void EventOpcodes() => Assert.Equal(0x02C2u, (uint)AcClient.Core.Messages.GameEventType.MagicUpdateEnchantment);
}
