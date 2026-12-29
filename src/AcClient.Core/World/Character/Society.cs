namespace AcClient.Core.World.Character;

public enum SocietyRank { None, Initiate, Adept, Knight, Lord, Master }

/// <summary>
/// A player's place in one of the three societies. Standing is the server's number: it grows with
/// the commendation ribbons handed in and with each promotion, and the rank follows from it.
/// </summary>
/// <param name="Name">"Celestial Hand", "Eldrytch Web" or "Radiant Blood".</param>
public sealed record Society(string Name, int Standing)
{
    /// <summary>PropertyInt: which society (1, 2 or 4), and the standing with each.</summary>
    public const uint FactionProperty = 281, CelestialHandProperty = 287, EldrytchWebProperty = 288, RadiantBloodProperty = 289;

    private static readonly (string Name, uint Standing, int Bit)[] All =
        [("Celestial Hand", CelestialHandProperty, 1), ("Eldrytch Web", EldrytchWebProperty, 2), ("Radiant Blood", RadiantBloodProperty, 4)];

    // The standing each rank starts at, as the retail client reads it; the standing that earns the
    // test for the next rank; and the most ribbons an officer takes in 20 hours.
    public static readonly IReadOnlyList<(SocietyRank Rank, int From, int TestAt, int Daily)> Ranks =
        [(SocietyRank.Initiate, 1, 95, 50), (SocietyRank.Adept, 101, 295, 100), (SocietyRank.Knight, 301, 595, 150), (SocietyRank.Lord, 601, 995, 200), (SocietyRank.Master, 1001, 0, 0)];

    /// <summary>The society these properties tell of (a character's own, or an appraised player's); null when in none.</summary>
    public static Society? From(Func<uint, int?> property)
    {
        int faction = property(FactionProperty) ?? 0;
        // By membership when it is known; otherwise the one there is standing with.
        var mine = All.Where(s => faction != 0 ? (faction & s.Bit) != 0 : property(s.Standing) is > 0).ToList();
        return mine.Count == 0 ? null : new Society(mine[0].Name, property(mine[0].Standing) ?? 0);
    }

    private (SocietyRank Rank, int From, int TestAt, int Daily) Step => Ranks.LastOrDefault(r => Standing >= r.From);

    public SocietyRank Rank => Step.Rank;

    /// <summary>The rank after this one; null for a master.</summary>
    public SocietyRank? Next => Rank == SocietyRank.Master ? null : Rank + 1;

    /// <summary>The standing at which the test for the next rank is given; 0 for a master.</summary>
    public int TestAt => Rank == SocietyRank.None ? 1 : Step.TestAt;

    /// <summary>Ribbons still to hand in before that test.</summary>
    public int ToTest => Math.Max(0, TestAt - Standing);

    /// <summary>The most ribbons that can be handed in every 20 hours at this rank; 0 when there is no such limit.</summary>
    public int DailyRibbons => Step.Daily;

    /// <summary>How far through this rank, 0 to 1.</summary>
    public float Progress => Rank switch
    {
        SocietyRank.None => 0,
        SocietyRank.Master => 1,
        _ => Math.Clamp((Standing - (Step.From - 1)) / (float)(TestAt - (Step.From - 1)), 0, 1),
    };

    /// <summary>"Celestial Hand, Knight".</summary>
    public string Title => Rank == SocietyRank.None ? Name : $"{Name}, {Rank}";

    /// <summary>Whether an item is a commendation ribbon of any society.</summary>
    public static bool IsRibbon(WorldObject item) => item.Name.Contains("Commendation Ribbon", StringComparison.OrdinalIgnoreCase);
}
