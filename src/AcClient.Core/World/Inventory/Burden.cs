namespace AcClient.Core.World.Inventory;

/// <summary>
/// Carrying capacity, worked out the way ACE does: 150 burden units per point of (current)
/// Strength, plus 30 per point for each "Might of the Seventh Mule" augmentation. Over 100%
/// you start to slow; at 200% you can't move; nothing more can be picked up past 300%.
/// </summary>
public static class Burden
{
    public const int UnitsPerStrength = 150, UnitsPerStrengthPerAugmentation = 30;

    /// <summary>The character's count of those augmentations (PropertyInt AugmentationIncreasedCarryingCapacity).</summary>
    public const uint AugmentationProperty = 230;

    /// <summary>Burden (as a fraction of capacity) past which movement slows, stops, and pick-ups are refused.</summary>
    public const double Slowed = 1.0, Immobile = 2.0, Limit = 3.0;

    /// <summary>Burden units the character carries at 100%.</summary>
    public static int Capacity(uint strength, int augmentations = 0) =>
        (int)Math.Min(int.MaxValue, (long)strength * (UnitsPerStrength + UnitsPerStrengthPerAugmentation * Math.Max(0, augmentations)));

    /// <summary>Burden carried as a fraction of capacity (1 = 100%); 0 when capacity is unknown.</summary>
    public static double Fraction(int burden, int capacity) => capacity <= 0 ? 0 : Math.Max(0, burden) / (double)capacity;
}
