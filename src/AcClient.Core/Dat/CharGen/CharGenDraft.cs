using AcClient.Core.Messages;
using AcClient.Core.World.Character;

namespace AcClient.Core.Dat.CharGen;

/// <summary>
/// A character being made: heritage, gender, look, profession, attributes and skills, with
/// the server's rules (each attribute 10..100 within the heritage's credits; skills trained
/// or specialized within its skill credits; skills that cost nothing come trained).
/// </summary>
public sealed class CharGenDraft
{
    public const int MinAttribute = 10, MaxAttribute = 100;
    public const int MaxNameLength = 32;
    private const int Unspecializable = 999;

    private readonly SkillAdvancement[] _skills = new SkillAdvancement[CharacterCreateRequest.SkillCount];
    private readonly uint[] _attributes = new uint[6];
    private readonly Random _random;

    public CharGenDraft(CharGenData data, SkillTable skills, int seed = 0)
    {
        Data = data;
        SkillTable = skills;
        _random = seed == 0 ? new Random() : new Random(seed);
        Heritages = data.Heritages.Where(h => !h.Name.StartsWith("Olthoi", StringComparison.OrdinalIgnoreCase) && h.Genders.Count > 0).ToArray();
        SetHeritage(Heritages[0]);
    }

    public CharGenData Data { get; }
    public SkillTable SkillTable { get; }

    /// <summary>The heritages a player may pick (the Olthoi need a special account).</summary>
    public IReadOnlyList<Heritage> Heritages { get; }

    public Heritage Heritage { get; private set; } = null!;
    public SexOptions Sex { get; private set; } = null!;
    public CharGenAppearance Appearance { get; private set; } = new();
    public int Template { get; private set; }
    public uint StartArea { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Raised whenever a choice changes.</summary>
    public event Action? Changed;

    public static readonly string[] AttributeNames = ["Strength", "Endurance", "Coordination", "Quickness", "Focus", "Self"];

    // ------------------------------------------------------------------ heritage, gender, look

    public void SetHeritage(Heritage heritage)
    {
        Heritage = heritage;
        uint gender = Sex?.Id ?? 1;
        Sex = heritage.Genders.FirstOrDefault(g => g.Id == gender) ?? heritage.Genders[0];
        ResetLook();
        StartArea = (uint)(heritage.PrimaryStartAreas.FirstOrDefault() is var a && a >= 0 && a < Data.StarterAreas.Count ? a : 0);
        ApplyTemplate(Math.Min(Template, heritage.Templates.Count - 1));
    }

    public void SetGender(SexOptions sex)
    {
        Sex = sex;
        ResetLook();
        Raise();
    }

    /// <summary>The towns this heritage may start in: its home town first.</summary>
    public IReadOnlyList<(uint Index, StarterArea Area)> StartAreas =>
        Heritage.PrimaryStartAreas.Concat(Heritage.SecondaryStartAreas).Distinct()
            .Where(i => i >= 0 && i < Data.StarterAreas.Count).Select(i => ((uint)i, Data.StarterAreas[i])).ToArray();

    private void ResetLook()
    {
        var s = Sex;
        Appearance = new CharGenAppearance
        {
            HeadgearStyle = CharGenAppearance.NoHeadgear,
            HairStyle = (uint)Math.Max(0, s.HairStyles.ToList().FindIndex(h => !h.Bald)),
            HeadgearColor = First(s.ClothingColors), ShirtColor = First(s.ClothingColors), PantsColor = Nth(s.ClothingColors, 1), FootwearColor = Nth(s.ClothingColors, 2),
            SkinHue = 0.5, HairHue = 0.5, HeadgearHue = 0.5, ShirtHue = 0.5, PantsHue = 0.5, FootwearHue = 0.5,
        };
    }

    private static uint First(IReadOnlyList<uint> list) => list.Count > 0 ? list[0] : 0;
    private static uint Nth(IReadOnlyList<uint> list, int i) => list.Count > 0 ? list[i % list.Count] : 0;

    /// <summary>The look options the screen steps through, with how many choices each has.</summary>
    public enum Feature { Skin, HairStyle, HairColor, HairShade, EyeColor, Eyes, Nose, Mouth, Headgear, HeadgearColor, Shirt, ShirtColor, Pants, PantsColor, Footwear, FootwearColor }

    /// <summary>Shades are stepped in tenths.</summary>
    public const int ShadeSteps = 11;

    public int Choices(Feature f) => f switch
    {
        Feature.Skin or Feature.HairShade => ShadeSteps,
        Feature.HairStyle => Sex.HairStyles.Count,
        Feature.HairColor => Sex.HairColors.Count,
        Feature.EyeColor => Sex.EyeColors.Count,
        Feature.Eyes => Sex.Eyes.Count,
        Feature.Nose => Sex.Noses.Count,
        Feature.Mouth => Sex.Mouths.Count,
        Feature.Headgear => Sex.Headgear.Count + 1, // "None" first
        Feature.Shirt => Sex.Shirts.Count,
        Feature.Pants => Sex.Pants.Count,
        Feature.Footwear => Sex.Footwear.Count,
        _ => Sex.ClothingColors.Count,
    };

    /// <summary>The current choice of a feature, 0-based.</summary>
    public int Choice(Feature f)
    {
        var a = Appearance;
        return f switch
        {
            Feature.Skin => Shade(a.SkinHue),
            Feature.HairShade => Shade(a.HairHue),
            Feature.HairStyle => (int)a.HairStyle,
            Feature.HairColor => (int)a.HairColor,
            Feature.EyeColor => (int)a.EyeColor,
            Feature.Eyes => (int)a.Eyes,
            Feature.Nose => (int)a.Nose,
            Feature.Mouth => (int)a.Mouth,
            Feature.Headgear => a.HeadgearStyle == CharGenAppearance.NoHeadgear ? 0 : (int)a.HeadgearStyle + 1,
            Feature.Shirt => (int)a.ShirtStyle,
            Feature.Pants => (int)a.PantsStyle,
            Feature.Footwear => (int)a.FootwearStyle,
            Feature.HeadgearColor => ColorIndex(a.HeadgearColor),
            Feature.ShirtColor => ColorIndex(a.ShirtColor),
            Feature.PantsColor => ColorIndex(a.PantsColor),
            _ => ColorIndex(a.FootwearColor),
        };
    }

    /// <summary>A short label for the current choice: a garment's name, "None", or "3 of 12".</summary>
    public string Describe(Feature f)
    {
        int c = Choice(f), n = Choices(f);
        return f switch
        {
            Feature.Headgear => c == 0 ? "None" : Sex.Headgear[c - 1].Name,
            Feature.Shirt when n > 0 => Sex.Shirts[c].Name,
            Feature.Pants when n > 0 => Sex.Pants[c].Name,
            Feature.Footwear when n > 0 => Sex.Footwear[c].Name,
            _ => n == 0 ? "-" : $"{c + 1} of {n}",
        };
    }

    public void Step(Feature f, int delta)
    {
        int n = Choices(f);
        if (n <= 1) return;
        Set(f, ((Choice(f) + delta) % n + n) % n);
    }

    public void Set(Feature f, int choice)
    {
        var a = Appearance;
        uint u = (uint)Math.Max(0, choice);
        switch (f)
        {
            case Feature.Skin: a.SkinHue = choice / (double)(ShadeSteps - 1); break;
            case Feature.HairShade: a.HairHue = choice / (double)(ShadeSteps - 1); break;
            case Feature.HairStyle: a.HairStyle = u; break;
            case Feature.HairColor: a.HairColor = u; break;
            case Feature.EyeColor: a.EyeColor = u; break;
            case Feature.Eyes: a.Eyes = u; break;
            case Feature.Nose: a.Nose = u; break;
            case Feature.Mouth: a.Mouth = u; break;
            case Feature.Headgear: a.HeadgearStyle = choice == 0 ? CharGenAppearance.NoHeadgear : u - 1; break;
            case Feature.Shirt: a.ShirtStyle = u; break;
            case Feature.Pants: a.PantsStyle = u; break;
            case Feature.Footwear: a.FootwearStyle = u; break;
            case Feature.HeadgearColor: a.HeadgearColor = Nth(Sex.ClothingColors, choice); break;
            case Feature.ShirtColor: a.ShirtColor = Nth(Sex.ClothingColors, choice); break;
            case Feature.PantsColor: a.PantsColor = Nth(Sex.ClothingColors, choice); break;
            case Feature.FootwearColor: a.FootwearColor = Nth(Sex.ClothingColors, choice); break;
        }
        Raise();
    }

    private static int Shade(double hue) => (int)Math.Round(hue * (ShadeSteps - 1));
    private int ColorIndex(uint template) => Math.Max(0, Sex.ClothingColors.ToList().IndexOf(template));

    /// <summary>A random look (not headgear: most start bare-headed), keeping heritage and gender.</summary>
    public void RandomizeLook()
    {
        foreach (var f in Enum.GetValues<Feature>())
            if (f != Feature.Headgear && Choices(f) > 0) Set(f, _random.Next(Choices(f)));
        var a = Appearance;
        a.SkinHue = _random.NextDouble();
        a.HairHue = _random.NextDouble();
        a.ShirtHue = _random.NextDouble(); a.PantsHue = _random.NextDouble(); a.FootwearHue = _random.NextDouble(); a.HeadgearHue = _random.NextDouble();
        Raise();
    }

    /// <summary>What the character looks like now.</summary>
    public CharGenLook.Result Look(Func<uint, PaletteSet?> paletteSets, Func<uint, ClothingTable?> clothing) =>
        CharGenLook.Build(Sex, Appearance, paletteSets, clothing);

    // ------------------------------------------------------------------ profession, attributes, skills

    public CharTemplate CurrentTemplate => Heritage.Templates[Template];

    /// <summary>A template whose attributes are all at the minimum (Adventurer): the player sets everything.</summary>
    public bool IsCustom(int template) => Heritage.Templates[template] is var t &&
        t.Strength + t.Endurance + t.Coordination + t.Quickness + t.Focus + t.Self <= 6 * MinAttribute && t.TrainedSkills.Count + t.SpecializedSkills.Count == 0;

    public void ApplyTemplate(int index)
    {
        Template = Math.Clamp(index, 0, Heritage.Templates.Count - 1);
        var t = CurrentTemplate;
        uint[] values = [t.Strength, t.Endurance, t.Coordination, t.Quickness, t.Focus, t.Self];
        if (IsCustom(Template))
        {
            // Spread the credits evenly so the player starts from something sensible.
            uint each = (uint)Math.Clamp(Heritage.AttributeCredits / 6, MinAttribute, MaxAttribute);
            Array.Fill(values, each);
            values[0] += (uint)Math.Max(0, Heritage.AttributeCredits - (int)each * 6);
        }
        values.CopyTo(_attributes, 0);
        ResetSkills();
        foreach (uint s in t.TrainedSkills) if (s < _skills.Length) _skills[s] = SkillAdvancement.Trained;
        foreach (uint s in t.SpecializedSkills) if (s < _skills.Length) _skills[s] = SkillAdvancement.Specialized;
        Raise();
    }

    private void ResetSkills()
    {
        for (uint i = 0; i < _skills.Length; i++)
            _skills[i] = SkillTable.Get(i) is null ? SkillAdvancement.Inactive : IsFree(i) ? SkillAdvancement.Trained : SkillAdvancement.Untrained;
    }

    public uint Attribute(int i) => _attributes[i];
    public int AttributesSpent => (int)_attributes.Sum(a => a);
    public int AttributesLeft => Heritage.AttributeCredits - AttributesSpent;

    /// <summary>Sets an attribute, held to 10..100 and to the credits left.</summary>
    public void SetAttribute(int i, int value)
    {
        int others = AttributesSpent - (int)_attributes[i];
        int max = Math.Min(MaxAttribute, Heritage.AttributeCredits - others);
        _attributes[i] = (uint)Math.Clamp(value, MinAttribute, Math.Max(MinAttribute, max));
        Raise();
    }

    /// <summary>The skills a player can see at creation, by name.</summary>
    public IEnumerable<SkillInfo> Skills => SkillTable.Skills.Values.Where(s => s.Id < _skills.Length).OrderBy(s => s.Name);

    public SkillAdvancement Skill(uint id) => id < _skills.Length ? _skills[id] : SkillAdvancement.Inactive;

    public int TrainCost(uint id) =>
        Heritage.Skills.FirstOrDefault(s => s.Skill == id) is { Skill: var k } o && k == id ? o.TrainCost : SkillTable.Get(id)?.TrainedCost ?? 0;

    /// <summary>The full cost of a specialized skill (training included).</summary>
    public int SpecializeCost(uint id) =>
        Heritage.Skills.FirstOrDefault(s => s.Skill == id) is { Skill: var k } o && k == id ? o.SpecializeCost : SkillTable.Get(id)?.SpecializedCost ?? 0;

    public bool IsFree(uint id) => SkillTable.Get(id) is not null && TrainCost(id) <= 0;
    public bool CanSpecialize(uint id) => SpecializeCost(id) < Unspecializable;

    public int Cost(uint id) => Skill(id) switch
    {
        SkillAdvancement.Specialized => SpecializeCost(id),
        SkillAdvancement.Trained => TrainCost(id),
        _ => 0,
    };

    public int SkillCreditsSpent => Enumerable.Range(0, _skills.Length).Sum(i => Cost((uint)i));
    public int SkillCreditsLeft => Heritage.SkillCredits - SkillCreditsSpent;

    /// <summary>Raises or lowers a skill one step if the credits allow it. Returns false when it can't.</summary>
    public bool SetSkill(uint id, SkillAdvancement to)
    {
        if (id >= _skills.Length || SkillTable.Get(id) is null) return false;
        if (to < SkillAdvancement.Trained && IsFree(id)) return false;
        if (to == SkillAdvancement.Specialized && !CanSpecialize(id)) return false;
        if (to == SkillAdvancement.Inactive) to = SkillAdvancement.Untrained;
        var was = _skills[id];
        _skills[id] = to;
        if (SkillCreditsLeft < 0) { _skills[id] = was; return false; }
        Raise();
        return true;
    }

    /// <summary>One step up: untrained to trained to specialized. False when it is at the top or the credits don't reach.</summary>
    public bool RaiseSkill(uint id) => Skill(id) switch
    {
        SkillAdvancement.Untrained => SetSkill(id, SkillAdvancement.Trained),
        SkillAdvancement.Trained => SetSkill(id, SkillAdvancement.Specialized),
        _ => false,
    };

    /// <summary>One step back down, which returns the credits. False when it is untrained, or free and trained.</summary>
    public bool LowerSkill(uint id) => Skill(id) switch
    {
        SkillAdvancement.Specialized => SetSkill(id, SkillAdvancement.Trained),
        SkillAdvancement.Trained => SetSkill(id, SkillAdvancement.Untrained),
        _ => false,
    };

    public bool CanRaiseSkill(uint id) => Skill(id) switch
    {
        SkillAdvancement.Untrained => TrainCost(id) <= SkillCreditsLeft,
        SkillAdvancement.Trained => CanSpecialize(id) && SpecializeCost(id) - TrainCost(id) <= SkillCreditsLeft,
        _ => false,
    };

    public bool CanLowerSkill(uint id) => Skill(id) == SkillAdvancement.Specialized || (Skill(id) == SkillAdvancement.Trained && !IsFree(id));

    // ------------------------------------------------------------------ name, checks, request

    /// <summary>Why the character can't be made yet, or null when it can.</summary>
    public string? Problem
    {
        get
        {
            if (NameProblem(Name) is { } n) return n;
            if (AttributesLeft < 0) return "Too many attribute points spent.";
            if (SkillCreditsLeft < 0) return "Too many skill credits spent.";
            return null;
        }
    }

    public static string? NameProblem(string name)
    {
        name = name.Trim();
        if (name.Length < 3) return "Enter a name of at least 3 letters.";
        if (name.Length > MaxNameLength) return $"Names can be at most {MaxNameLength} characters.";
        if (!char.IsLetter(name[0])) return "Names must start with a letter.";
        if (name.Any(c => !(char.IsLetter(c) || c is ' ' or '\'' or '-'))) return "Names may only use letters, spaces, apostrophes and hyphens.";
        return null;
    }

    public CharacterCreateRequest ToRequest() => new()
    {
        Heritage = Heritage.Id,
        Gender = Sex.Id,
        Appearance = Appearance.Copy(),
        Template = Template,
        Strength = _attributes[0], Endurance = _attributes[1], Coordination = _attributes[2],
        Quickness = _attributes[3], Focus = _attributes[4], Self = _attributes[5],
        Skills = _skills.ToArray(),
        Name = Name.Trim(),
        StartArea = StartArea,
    };

    private void Raise() => Changed?.Invoke();
}
