using System.Globalization;
using System.Text.RegularExpressions;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>A VTClassic requirement's kind (VTClassic's eLootRuleType), the number in a rule's info line.</summary>
public enum VTankLootRuleType
{
    Unsupported = -1,
    SpellNameMatch = 0,
    StringValueMatch = 1,
    LongValKeyLE = 2,
    LongValKeyGE = 3,
    DoubleValKeyLE = 4,
    DoubleValKeyGE = 5,
    DamagePercentGE = 6,
    ObjectClass = 7,
    SpellCountGE = 8,
    SpellMatch = 9,
    MinDamageGE = 10,
    LongValKeyFlagExists = 11,
    LongValKeyE = 12,
    LongValKeyNE = 13,
    AnySimilarColor = 14,
    SimilarColorArmorType = 15,
    SlotSimilarColor = 16,
    SlotExactPalette = 17,
    CharacterSkillGE = 1000,
    CharacterMainPackEmptySlotsGE = 1001,
    CharacterLevelGE = 1002,
    CharacterLevelLE = 1003,
    CharacterBaseSkill = 1004,
    BuffedMedianDamageGE = 2000,
    BuffedMissileDamageGE = 2001,
    BuffedLongValKeyGE = 2003,
    BuffedDoubleValKeyGE = 2005,
    CalcdBuffedTinkedDamageGE = 2006,
    TotalRatingsGE = 2007,
    CalcedBuffedTinkedTargetMeleeGE = 2008,
    DisabledRule = 9999,
}

/// <summary>
/// One requirement of a rule: its type and its data lines, as the file has them. Data shapes:
/// SpellNameMatch [regex]; StringValueMatch [regex, string key]; Long/Double key compares and
/// the buffed ones [value, key]; ObjectClass [class]; SpellCountGE [n]; SpellMatch [regex,
/// regex not, count]; MinDamageGE, BuffedMedianDamageGE, TotalRatingsGE and the character
/// level / pack slot ones [value]; LongValKeyFlagExists [flags, key]; CharacterSkillGE [value,
/// skill]; CharacterBaseSkill [skill, min, max]; the similar-colour
/// ones [red, green, blue, hue apart, saturation and brightness apart] and then an armour group or a palette slot; DisabledRule [true/false].
/// </summary>
public sealed class VTankLootRequirement
{
    private Regex?[]? _regex;

    public VTankLootRuleType Type { get; private init; }
    /// <summary>The number in the file (kept for types this client doesn't know).</summary>
    public int RawType { get; private init; }
    public IReadOnlyList<string> Data { get; private init; } = Array.Empty<string>();

    public static VTankLootRequirement Create(int type, IReadOnlyList<string> data) => new()
    {
        RawType = type,
        Type = Enum.IsDefined(typeof(VTankLootRuleType), type) ? (VTankLootRuleType)type : VTankLootRuleType.Unsupported,
        Data = data,
    };

    /// <summary>
    /// Whether this client can check it. Unsupported requirements never match, so their rules never
    /// fire, and nothing they might have kept is sold or salvaged: a type this client doesn't know, or
    /// an armour group VTClassic's list (read from its folder) doesn't have.
    /// </summary>
    public bool Supported => Type switch
    {
        VTankLootRuleType.Unsupported => false,
        VTankLootRuleType.SimilarColorArmorType => VTankColors.Group(Text(5)).Length > 0,
        _ => true,
    };

    /// <summary>Whether it may need the item appraised (VTClassic's MayRequireID).</summary>
    public bool MayNeedAppraisal => Type switch
    {
        VTankLootRuleType.ObjectClass or VTankLootRuleType.DisabledRule
            or VTankLootRuleType.CharacterSkillGE or VTankLootRuleType.CharacterMainPackEmptySlotsGE
            or VTankLootRuleType.CharacterLevelGE or VTankLootRuleType.CharacterLevelLE
            or VTankLootRuleType.CharacterBaseSkill or VTankLootRuleType.SlotExactPalette
            or VTankLootRuleType.DamagePercentGE or VTankLootRuleType.AnySimilarColor
            or VTankLootRuleType.SimilarColorArmorType or VTankLootRuleType.SlotSimilarColor => false,
        VTankLootRuleType.StringValueMatch => Key(1) is not (1 or VTankLootKeys.SecondaryName),
        VTankLootRuleType.LongValKeyLE or VTankLootRuleType.LongValKeyGE or VTankLootRuleType.LongValKeyE
            or VTankLootRuleType.LongValKeyNE or VTankLootRuleType.LongValKeyFlagExists => !VTankLootKeys.LongInHeader(Key(1)),
        _ => Supported,
    };

    public string Text(int i) => i < Data.Count ? Data[i] : "";

    public int Int(int i) => int.TryParse(Text(i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v
        : double.TryParse(Text(i).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (int)d : 0;

    public double Double(int i) => double.TryParse(Text(i).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    public uint Key(int i) => uint.TryParse(Text(i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v
        : int.TryParse(Text(i).Trim(), out int s) ? unchecked((uint)s) : 0;

    public bool Bool(int i) => Text(i).Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Data line <paramref name="i"/> as a regular expression (case-insensitive); null when empty or bad.</summary>
    public Regex? Regex(int i)
    {
        _regex ??= new Regex?[Math.Max(1, Data.Count)];
        if (i >= _regex.Length) return null;
        if (_regex[i] is { } done) return done;
        string pattern = Text(i);
        if (pattern.Length == 0) return null;
        try
        {
            return _regex[i] = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The similar-colour rules: the colour looked for (red, green and blue lines), and how far off hue, then saturation and brightness, may be.</summary>
    public System.Drawing.Color Color => System.Drawing.Color.FromArgb(Channel(0), Channel(1), Channel(2));
    public double MaxHue => Double(3);
    public double MaxSaturationValue => Double(4);
    private int Channel(int i) => Math.Clamp(Int(i), 0, 255);
    private string ColorText => $"#{Channel(0):X2}{Channel(1):X2}{Channel(2):X2}";

    /// <summary>The requirement as VTClassic's editor shows it.</summary>
    public string Describe() => Type switch
    {
        VTankLootRuleType.SpellNameMatch => $"Spell matches {Text(0)}",
        VTankLootRuleType.StringValueMatch => $"{VTankLootKeys.StringName(Key(1))} matches {Text(0)}",
        VTankLootRuleType.LongValKeyLE => $"{VTankLootKeys.LongName(Key(1))} <= {Text(0)}",
        VTankLootRuleType.LongValKeyGE => $"{VTankLootKeys.LongName(Key(1))} >= {Text(0)}",
        VTankLootRuleType.LongValKeyE => $"{VTankLootKeys.LongName(Key(1))} == {VTankLootKeys.LongValueText(Key(1), Int(0))}",
        VTankLootRuleType.LongValKeyNE => $"{VTankLootKeys.LongName(Key(1))} != {VTankLootKeys.LongValueText(Key(1), Int(0))}",
        VTankLootRuleType.LongValKeyFlagExists => $"{VTankLootKeys.LongName(Key(1))} has flags 0x{Int(0):X}",
        VTankLootRuleType.DoubleValKeyLE => $"{VTankLootKeys.DoubleName(Key(1))} <= {Text(0)}",
        VTankLootRuleType.DoubleValKeyGE => $"{VTankLootKeys.DoubleName(Key(1))} >= {Text(0)}",
        VTankLootRuleType.DamagePercentGE => $"Damage % >= {Text(0)} (never true, in VTClassic too)",
        VTankLootRuleType.ObjectClass => $"Class = {(VTankObjectClass)Int(0)}",
        VTankLootRuleType.SpellCountGE => $"Spells >= {Text(0)}",
        VTankLootRuleType.SpellMatch => Text(1).Length > 0
            ? $"{Text(2)}+ spells match {Text(0)}, not {Text(1)}" : $"{Text(2)}+ spells match {Text(0)}",
        VTankLootRuleType.MinDamageGE => $"Min damage >= {Text(0)}",
        VTankLootRuleType.CharacterSkillGE => $"My buffed {VTankLootKeys.SkillName(Int(1))} >= {Text(0)}",
        VTankLootRuleType.CharacterMainPackEmptySlotsGE => $"Free main pack slots >= {Text(0)}",
        VTankLootRuleType.CharacterLevelGE => $"My level >= {Text(0)}",
        VTankLootRuleType.CharacterLevelLE => $"My level <= {Text(0)}",
        VTankLootRuleType.CharacterBaseSkill => $"My base {VTankLootKeys.SkillName(Int(0))} in {Text(1)}-{Text(2)}",
        VTankLootRuleType.BuffedMedianDamageGE => $"Buffed median damage >= {Text(0)}",
        VTankLootRuleType.BuffedMissileDamageGE => $"Buffed missile damage >= {Text(0)}",
        VTankLootRuleType.BuffedLongValKeyGE => $"Buffed {VTankLootKeys.LongName(Key(1))} >= {Text(0)}",
        VTankLootRuleType.BuffedDoubleValKeyGE => $"Buffed {VTankLootKeys.DoubleName(Key(1))} >= {Text(0)}",
        VTankLootRuleType.CalcdBuffedTinkedDamageGE => $"Buffed tinked damage >= {Text(0)}",
        VTankLootRuleType.TotalRatingsGE => $"Total ratings >= {Text(0)}",
        VTankLootRuleType.CalcedBuffedTinkedTargetMeleeGE => $"Melee target: {Text(0)} DoT, {Text(1)} md, {Text(2)} a",
        VTankLootRuleType.AnySimilarColor => $"Any colour like {ColorText}",
        VTankLootRuleType.SimilarColorArmorType => $"{Text(5)} colour like {ColorText}",
        VTankLootRuleType.SlotSimilarColor => $"Slot {Text(5)} colour like {ColorText}",
        VTankLootRuleType.SlotExactPalette => $"Slot {Text(0)} palette 0x{Int(1):X}",
        VTankLootRuleType.DisabledRule => Bool(0) ? "Disabled" : "Enabled",
        _ => $"Unknown requirement {RawType}",
    };

    public override string ToString() => Describe() + (Supported ? "" : " (not supported)");
}
