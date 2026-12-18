namespace AcClient.Core.World;

public readonly record struct Vital(uint Current, uint Max)
{
    public float Fraction => Max == 0 ? 0 : Math.Clamp(Current / (float)Max, 0, 1);
}

/// <summary>
/// The player's character sheet, as far as the HUD needs it. The server sends current vitals
/// and the ranks that make up the maximums; maximums are derived the way the retail client does
/// before buffs (health = endurance/2, stamina = endurance, mana = self, plus raised ranks).
/// </summary>
public sealed class CharacterSheet
{
    public string Name { get; set; } = "";
    public int Level { get; set; }

    /// <summary>Heritage group (PropertyInt 188): 1 Aluvian, 2 Gharu'ndim, 3 Sho, 4 Viamontian, ...; 0 = unknown.</summary>
    public int Heritage { get; set; }

    public uint Strength { get; set; }
    public uint Endurance { get; set; }
    public uint Quickness { get; set; }
    public uint Coordination { get; set; }
    public uint Focus { get; set; }
    public uint Self { get; set; }

    /// <summary>Ranks raised (plus innate) for each vital, indexed Health, Stamina, Mana.</summary>
    public uint[] VitalRanks { get; } = new uint[3];
    public uint[] VitalCurrent { get; } = new uint[3];

    public Vital Health => new(VitalCurrent[0], Endurance / 2 + VitalRanks[0]);
    public Vital Stamina => new(VitalCurrent[1], Endurance + VitalRanks[1]);
    public Vital Mana => new(VitalCurrent[2], Self + VitalRanks[2]);
}
