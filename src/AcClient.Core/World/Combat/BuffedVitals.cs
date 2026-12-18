namespace AcClient.Core.World.Combat;

/// <summary>
/// The player's vital maximums with the spells in effect, worked out the way the server does:
/// attribute spells change the attributes the maximums come from (stamina = endurance,
/// health = endurance / 2, mana = self), then vital spells multiply and add, and vitae
/// multiplies everything. Only the strongest spell of each kind counts.
/// </summary>
public static class BuffedVitals
{
    // Enchantment stat mod type flags (ACE's EnchantmentTypeFlags).
    public const uint AttributeFlag = 0x1, SecondAttFlag = 0x2, MultiplicativeFlag = 0x4000, AdditiveFlag = 0x8000, VitaeFlag = 0x800000;
    // Attribute keys (1 strength .. 6 self) and vital keys (max health 1, max stamina 3, max mana 5).
    public const uint Endurance = 2, Self = 6;
    public const uint MaxHealth = 1, MaxStamina = 3, MaxMana = 5;

    /// <summary>The three vitals with buffed maximums, indexed health, stamina, mana.</summary>
    public static Vital[] Of(CharacterSheet sheet, IEnumerable<Enchantment> inForce)
    {
        double endurance = sheet.Endurance, self = sheet.Self;
        double[] mult = [1, 1, 1], add = [0, 0, 0];
        foreach (var e in inForce)
        {
            uint t = e.StatModType;
            bool multiplies = (t & MultiplicativeFlag) != 0 || e.IsVitae, adds = (t & AdditiveFlag) != 0 && !multiplies;
            if (e.IsVitae || (t & VitaeFlag) != 0)
            {
                for (int i = 0; i < 3; i++) mult[i] *= e.StatModValue;
                continue;
            }
            if ((t & AttributeFlag) != 0)
            {
                ref double attr = ref e.StatModKey == Endurance ? ref endurance : ref self;
                if (e.StatModKey != Endurance && e.StatModKey != Self) continue;
                if (multiplies) attr *= e.StatModValue; else if (adds) attr += e.StatModValue;
            }
            else if ((t & SecondAttFlag) != 0 && IndexOf(e.StatModKey) is int i)
            {
                if (multiplies) mult[i] *= e.StatModValue; else if (adds) add[i] += e.StatModValue;
            }
        }
        uint[] baseMax =
        [
            (uint)Math.Round(Math.Max(0, endurance) / 2, MidpointRounding.AwayFromZero) + sheet.VitalRanks[0],
            (uint)Math.Max(0, Math.Round(endurance)) + sheet.VitalRanks[1],
            (uint)Math.Max(0, Math.Round(self)) + sheet.VitalRanks[2],
        ];
        var result = new Vital[3];
        for (int i = 0; i < 3; i++)
        {
            uint current = sheet.VitalCurrent[i];
            uint max = (uint)Math.Max(1, Math.Round(baseMax[i] * mult[i] + add[i]));
            // A vital is never above its maximum: when it is, the estimate is short (a spell not
            // understood), so the current value is the better floor.
            result[i] = new Vital(current, Math.Max(max, current));
        }
        return result;
    }

    /// <summary>The spells that count: the strongest of each kind (see <see cref="BuffList.Group"/>).</summary>
    public static Vital[] Of(CharacterSheet sheet, EnchantmentRegistry registry)
    {
        var (buffs, debuffs) = BuffList.Group(registry.Snapshot());
        return Of(sheet, buffs.Concat(debuffs).Select(b => b.Spell));
    }

    private static int? IndexOf(uint key) => key switch { MaxHealth => 0, MaxStamina => 1, MaxMana => 2, _ => null };
}
