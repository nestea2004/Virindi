namespace AcClient.Core.World.Inventory;

/// <summary>What a burden means for moving and picking things up, for the on-screen readout.</summary>
public enum BurdenLevel { Fine, Slowed, Immobile, Full }

/// <summary>The burden readout's words: the share carried, the change, and what it means.</summary>
public static class BurdenReading
{
    public static BurdenLevel Level(double fraction) =>
        fraction >= Burden.Limit ? BurdenLevel.Full
        : fraction >= Burden.Immobile ? BurdenLevel.Immobile
        : fraction > Burden.Slowed ? BurdenLevel.Slowed
        : BurdenLevel.Fine;

    /// <summary>Whole percent, rounded down (100% is still fine; 101% slows you).</summary>
    public static int Percent(double fraction) => (int)Math.Floor(fraction * 100 + 1e-9);

    /// <summary>"Burden 87%", with the change since the last reading ("(+4%)") when there is one.</summary>
    public static string Text(double fraction, double? before)
    {
        string text = $"Burden {Percent(fraction)}%";
        if (before is { } b)
        {
            int change = Percent(fraction) - Percent(b);
            if (change != 0) text += change > 0 ? $" (+{change}%)" : $" ({change}%)";
        }
        return Level(fraction) switch
        {
            BurdenLevel.Slowed => text + ": slowed",
            BurdenLevel.Immobile => text + ": too heavy to move",
            BurdenLevel.Full => text + ": can't pick up more",
            _ => text,
        };
    }
}
