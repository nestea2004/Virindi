using System.Globalization;

namespace AcClient.Core.World.Character;

/// <summary>
/// The Character Information panel's text, from the character's description (PlayerDescription
/// properties, ACE's numbers): birth, time played, deaths, enlightenment, the three endurance
/// benefits, innate attributes, chess and fishing, masteries, augmentations and luminance auras.
/// Each paragraph is one list of lines; what the server never sent is left out.
/// </summary>
public static class CharacterInfo
{
    // PropertyInt ids (ACE's PropertyInt, all sent at login).
    public const uint CreationTimestamp = 98, Enlightenment = 390, ChessRank = 181, FishingSkill = 192,
        MeleeMastery = 354, RangedMastery = 355, SummoningMastery = 362;

    /// <summary>The five grades of the endurance benefits, lowest first (the retail client's words).</summary>
    public static readonly string[] Grades = ["Poor", "Mediocre", "Hardy", "Resilient", "Indomitable"];

    /// <summary>
    /// The grade of natural and drain resistance: from base Strength + Endurance, none at 200 or
    /// less, full (50%) at 500, in five equal steps (ACE: 1 - (sum - 200) / 600, floored at 0.5).
    /// </summary>
    public static string ResistanceGrade(uint strength, uint endurance) => Grade(strength + endurance, 200, 500);

    /// <summary>The grade of the regeneration bonus: base Strength + twice Endurance, none at 200, the 110% cap at 860 (ACE).</summary>
    public static string RegenerationGrade(uint strength, uint endurance) => Grade(strength + 2 * endurance, 200, 860);

    private static string Grade(uint sum, uint from, uint to)
    {
        if (sum <= from) return Grades[0];
        double share = Math.Clamp((sum - from) / (double)(to - from), 0, 1);
        return Grades[Math.Min(Grades.Length - 1, (int)(share * Grades.Length))];
    }

    /// <summary>"1 day 11 hours 22 minutes 4 seconds" (parts that are 0 left out).</summary>
    public static string Played(long seconds)
    {
        seconds = Math.Max(0, seconds);
        var parts = new List<string>();
        void Part(long n, string unit) { if (n > 0) parts.Add($"{n} {unit}{(n == 1 ? "" : "s")}"); }
        Part(seconds / 86400, "day");
        Part(seconds / 3600 % 24, "hour");
        Part(seconds / 60 % 60, "minute");
        Part(seconds % 60, "second");
        return parts.Count == 0 ? "0 seconds" : string.Join(" ", parts);
    }

    /// <summary>What a mastery (ACE's WeaponType) is called in the panel.</summary>
    public static string? MasteryName(int weaponType) => weaponType switch
    {
        1 => "Unarmed Combat", 2 => "Swords", 3 => "Axes", 4 => "Maces", 5 => "Spears", 6 => "Daggers", 7 => "Staves",
        8 => "Bows", 9 => "Crossbows", 10 => "Thrown Weapons", 11 => "Two-Handed Weapons", 12 => "Magical Spells",
        _ => null,
    };

    /// <summary>Summoning masteries.</summary>
    public static string? SummoningName(int mastery) => mastery switch { 1 => "Primalist", 2 => "Necromancer", 3 => "Naturalist", _ => null };

    // Augmentations: PropertyInt id, and the words for having it (n: how many times).
    private static readonly (uint Id, Func<int, string> Words)[] Augmentations =
    [
        (218, n => $"Your innate Strength is raised ({n})."), (219, n => $"Your innate Endurance is raised ({n})."),
        (220, n => $"Your innate Coordination is raised ({n})."), (221, n => $"Your innate Quickness is raised ({n})."),
        (222, n => $"Your innate Focus is raised ({n})."), (223, n => $"Your innate Self is raised ({n})."),
        (224, _ => "Salvaging is specialized."), (225, _ => "Item Tinkering is specialized."),
        (226, _ => "Armor Tinkering is specialized."), (227, _ => "Magic Item Tinkering is specialized."),
        (228, _ => "Weapon Tinkering is specialized."), (229, _ => "You can carry an extra pack."),
        (230, n => $"You can carry more ({n * 20}% more burden)."), (231, n => $"You drop fewer items on death ({n})."),
        (232, _ => "Your spells remain when you die."), (233, _ => "You take fewer critical hits."),
        (234, _ => "You earn more experience."), (235, _ => "You get more salvage."),
        (236, _ => "Your imbues are likelier to succeed."), (237, n => $"Your vitals regenerate faster ({n})."),
        (238, _ => "Your spells last longer."),
        (240, n => $"You resist slashing damage ({n})."), (241, n => $"You resist piercing damage ({n})."),
        (242, n => $"You resist bludgeoning damage ({n})."), (243, n => $"You resist acid damage ({n})."),
        (244, n => $"You resist fire damage ({n})."), (245, n => $"You resist cold damage ({n})."),
        (246, n => $"You resist lightning damage ({n})."),
        (294, _ => "Creature magic is infused (no components)."), (295, _ => "Item magic is infused (no components)."),
        (296, _ => "Life magic is infused (no components)."), (297, _ => "War magic is infused (no components)."),
        (328, _ => "Void magic is infused (no components)."),
        (298, _ => "You land critical hits more often."), (299, _ => "Your critical hits strike harder."),
        (300, _ => "Your melee skills are raised."), (301, _ => "Your missile skills are raised."),
        (302, _ => "Your magic skills are raised."), (309, n => $"Your damage rating is raised by {n * 3}."),
        (310, n => $"Your damage reduction rating is raised by {n * 3}."), (326, _ => "Jack of All Trades: all your skills are raised."),
    ];

    // Luminance auras: PropertyInt id, name, and what the points do (n: the points).
    private static readonly (uint Id, string Name, Func<int, string> Effect)[] Auras =
    [
        (333, "Aura of Valor", n => $"Your damage rating is increased by {n}."),
        (334, "Aura of Protection", n => $"Your damage reduction rating is increased by {n}."),
        (335, "Aura of Glory", n => $"Your critical damage rating is increased by {n}."),
        (336, "Aura of Temperance", n => $"Your critical damage reduction rating is increased by {n}."),
        (337, "Aura of Aetheric Force", n => $"Your Aetheria's surges are stronger by a rating of {n}."),
        (338, "Aura of Aetheric Vision", n => $"Your Aetheria's chance to surge is increased by a rating of {n}."),
        (339, "Aura of Mana Flow", n => $"Your items use less mana, by a rating of {n * 5}."),
        (340, "Aura of Mana Infusion", n => $"Mana stones give more mana, by a rating of {n * 5}."),
        (341, "Aura of Vitality", n => $"Your maximum vitals are increased by {n}."),
        (342, "Aura of Purity", n => $"Healing on you is increased by a rating of {n}."),
        (343, "Aura of the Craftsman", n => $"Your tinkering skills are increased by {n} when crafting."),
        (344, "Aura of Specialization", n => $"Your specialized skills are increased by {n * 2}."),
        (365, "Aura of the World", n => $"The base values of all your skills are increased by {n}."),
    ];

    /// <summary>
    /// The panel's paragraphs. <paramref name="zone"/> is the time zone for the birth date (local
    /// when null); <paramref name="burden"/> is (carried, capacity) when known;
    /// <paramref name="ratings"/> come from appraising yourself, the one place the server adds them up.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Paragraphs(CharacterStats s, TimeZoneInfo? zone = null, (int Carried, int Capacity)? burden = null,
        IReadOnlyList<(string Label, int Value)>? ratings = null)
    {
        var paragraphs = new List<IReadOnlyList<string>>();
        void Add(List<string> lines) { if (lines.Count > 0) paragraphs.Add(lines); }

        var life = new List<string>();
        if (s.Int(CreationTimestamp) is int born and > 0)
        {
            var at = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(born), zone ?? TimeZoneInfo.Local);
            life.Add($"You were born on {at.ToString("M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture)}.");
        }
        if (s.Age > 0) life.Add($"You have played for {Played(s.Age)}.");
        if (s.Int(CharacterStats.PropDeaths) is not null)
            life.Add(s.Deaths == 1 ? "You have died once." : s.Deaths == 0 ? "You have never died." : $"You have died {s.Deaths:N0} times.");
        if (s.Int(Enlightenment) is int tiers and > 0) life.Add($"Enlightenment Tiers: {tiers}");
        Add(life);

        if (burden is { Capacity: > 0 } b)
            Add([$"Burden: {b.Carried:N0} of {b.Capacity:N0} ({b.Carried * 100L / b.Capacity}%)"]);

        uint str = s.Attribute(AttributeId.Strength).Base, end = s.Attribute(AttributeId.Endurance).Base;
        if (str > 0 || end > 0)
        {
            string resist = ResistanceGrade(str, end);
            Add([$"Natural Resistances: {resist}", $"Drain Resistances: {resist}", $"Regeneration Bonus: {RegenerationGrade(str, end)}"]);
        }

        if (ratings is { Count: > 0 })
        {
            paragraphs.Add(["Ratings:"]);
            Add(ratings.Select(r => $"{r.Label}: {r.Value:+0;-0}").ToList());
        }

        var innate = new List<string>();
        foreach (var a in s.Attributes)
            if (a.Start > 0) innate.Add($"Innate {a.Id}: {a.Start}");
        Add(innate);

        var games = new List<string>();
        if (s.Int(ChessRank) is int chess) games.Add($"Chess Rank: {chess:N0}");
        if (s.Int(FishingSkill) is int fishing) games.Add($"Fishing Skill: {fishing:N0}");
        Add(games);

        var mastery = new List<string>();
        if (s.Int(MeleeMastery) is int melee && MasteryName(melee) is { } m) mastery.Add($"Your melee mastery is {m}.");
        if (s.Int(RangedMastery) is int ranged && MasteryName(ranged) is { } r) mastery.Add($"Your ranged mastery is {r}.");
        if (s.Int(SummoningMastery) is int summon && SummoningName(summon) is { } su) mastery.Add($"Your summoning mastery is {su}.");
        Add(mastery);

        var augs = Augmentations.Where(a => s.Int(a.Id) is > 0).Select(a => a.Words(s.Int(a.Id)!.Value)).ToList();
        if (augs.Count > 0) { paragraphs.Add(["Augmentations:"]); foreach (var line in augs) paragraphs.Add([line]); }

        var auras = Auras.Where(a => s.Int(a.Id) is > 0).ToList();
        if (auras.Count > 0)
        {
            paragraphs.Add(["Luminance Augmentations:"]);
            foreach (var (id, name, effect) in auras) paragraphs.Add([$"{name}. {effect(s.Int(id)!.Value)}"]);
        }
        return paragraphs;
    }
}
