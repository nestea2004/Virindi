namespace AcClient.Core.World.Inventory;

/// <summary>How many to take off a stack when it is split (Shift-drag).</summary>
public static class StackSplit
{
    private static readonly int[] Fixed = [25, 15, 10, 5, 2, 1];

    /// <summary>
    /// The quick amounts offered for a stack of <paramref name="stack"/>: all but one, half, then
    /// 25, 15, 10, 5, 2 and 1, largest first, each once and each leaving at least one behind.
    /// None for a single item.
    /// </summary>
    public static IReadOnlyList<int> Presets(int stack)
    {
        if (stack < 2) return [];
        return new[] { stack - 1, stack / 2 }.Concat(Fixed)
            .Where(n => n >= 1 && n < stack).Distinct().OrderByDescending(n => n).ToList();
    }

    /// <summary>The amount first shown for a stack: half (at least one).</summary>
    public static int Default(int stack) => Math.Max(1, stack / 2);

    /// <summary>A chosen amount kept between one and the whole stack.</summary>
    public static int Clamp(int amount, int stack) => Math.Clamp(amount, 1, Math.Max(1, stack));
}
