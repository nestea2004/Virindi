using System.Text.RegularExpressions;
using AcClient.Core.Automation.Loot;

namespace AcClient.Core.Automation.VTank.Loot;

/// <summary>What a requirement (or a rule) says about an item.</summary>
public enum VTankMatch { No, Yes, NeedsAppraisal }

/// <summary>The character facts VTClassic's character requirements read.</summary>
public interface IVTankLootCharacter
{
    int Level { get; }
    /// <summary>A skill's level by AC skill id (with buffs, or base); null when it can't be worked out.</summary>
    int? Skill(int id, bool buffed);
    /// <summary>Empty slots in the main pack.</summary>
    int MainPackFreeSlots { get; }
}

/// <summary>A profile's verdict on an item.</summary>
public readonly record struct VTankLootDecision(VTankLootAction Action, VTankLootRule? Rule, bool NeedsAppraisal)
{
    public static readonly VTankLootDecision Nothing = new(VTankLootAction.NoLoot, null, false);

    /// <summary>Whether to pick the item up (everything but NoLoot; KeepUpTo was already counted).</summary>
    public bool Loot => !NeedsAppraisal && Rule is not null && Action != VTankLootAction.NoLoot;

    public string Reason => Rule is null ? "no rule" : $"{Rule.ActionText}: {Rule.Name.Trim()}";
}

/// <summary>
/// VTClassic's decision: rules in file order, skipping disabled ones; the first rule whose
/// requirements all match decides. A requirement that needs an appraisal the item doesn't have
/// yet stops the search (that rule might be the one), unless the item is <c>final</c> (it won't be
/// appraised: unknown values count as Decal's defaults). KeepUpTo rules match only while fewer
/// than their count of matching items are carried.
/// </summary>
public sealed class VTankLootEvaluator(VTankLootProfile profile)
{
    public VTankLootProfile Profile { get; } = profile;

    /// <summary>The character, for the character requirements; null: those never match.</summary>
    public IVTankLootCharacter? Character { get; set; }

    /// <summary>How many carried items a rule matches (for KeepUpTo); null: counted as none.</summary>
    public Func<VTankLootRule, int>? CarriedMatching { get; set; }

    /// <summary>A palette's colours, for the similar-colour requirements.</summary>
    public Func<uint, uint[]?>? Palettes { get; set; } = id => VTankColors.Palettes?.Invoke(id);

    public VTankLootDecision Decide(LootItem item, bool final = false)
    {
        item = Prepare(item, final);
        foreach (var rule in Profile.Rules)
        {
            if (rule.Disabled) continue;
            switch (MatchPrepared(rule, item))
            {
                case VTankMatch.No: continue;
                case VTankMatch.NeedsAppraisal: return new VTankLootDecision(rule.Action, rule, true);
            }
            if (rule.Action == VTankLootAction.KeepUpTo)
            {
                int have = CarriedMatching?.Invoke(rule) ?? 0;
                if (have >= rule.KeepCount) return new VTankLootDecision(VTankLootAction.NoLoot, rule, false);
            }
            return new VTankLootDecision(rule.Action, rule, false);
        }
        return VTankLootDecision.Nothing;
    }

    /// <summary>Whether every requirement of a rule matches (No as soon as one fails).</summary>
    public VTankMatch Match(VTankLootRule rule, LootItem item, bool final = false) => MatchPrepared(rule, Prepare(item, final));

    /// <summary>A final item without an appraisal reads as appraised with nothing set (Decal's defaults).</summary>
    private static LootItem Prepare(LootItem item, bool final) =>
        item.Appraisal is null && final ? new LootItem(item.Object, new World.Appraisal.ItemAppraisal { Guid = item.Guid }) : item;

    private VTankMatch MatchPrepared(VTankLootRule rule, LootItem item)
    {
        bool waiting = false;
        foreach (var q in rule.Requirements)
        {
            if (q.Type == VTankLootRuleType.DisabledRule) continue;
            switch (MatchPrepared(q, item))
            {
                case VTankMatch.No: return VTankMatch.No;
                case VTankMatch.NeedsAppraisal: waiting = true; break;
            }
        }
        return waiting ? VTankMatch.NeedsAppraisal : VTankMatch.Yes;
    }

    private static VTankMatch Of(bool b) => b ? VTankMatch.Yes : VTankMatch.No;

    public VTankMatch Match(VTankLootRequirement q, LootItem item, bool final = false) => MatchPrepared(q, Prepare(item, final));

    private VTankMatch MatchPrepared(VTankLootRequirement q, LootItem view)
    {
        if (!q.Supported) return VTankMatch.No;
        bool unknown = view.Appraisal is null;
        switch (q.Type)
        {
            case VTankLootRuleType.SpellNameMatch:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(q.Regex(0) is { } any && view.Spells.Any(s => Safe(any, s)));
            case VTankLootRuleType.StringValueMatch:
            {
                string? s = VTankLootKeys.String(view, q.Key(1));
                if (s is null) return VTankMatch.NeedsAppraisal;
                return Of(q.Regex(0) is { } rx && Safe(rx, s));
            }
            case VTankLootRuleType.LongValKeyLE: return Compare(VTankLootKeys.Long(view, q.Key(1)), v => v <= q.Int(0));
            case VTankLootRuleType.LongValKeyGE: return Compare(VTankLootKeys.Long(view, q.Key(1)), v => v >= q.Int(0));
            case VTankLootRuleType.LongValKeyE: return Compare(VTankLootKeys.Long(view, q.Key(1)), v => v == q.Int(0));
            case VTankLootRuleType.LongValKeyNE: return Compare(VTankLootKeys.Long(view, q.Key(1)), v => v != q.Int(0));
            case VTankLootRuleType.LongValKeyFlagExists:
                return Compare(VTankLootKeys.Long(view, q.Key(1)), v => (v & q.Int(0)) == q.Int(0) && q.Int(0) != 0);
            case VTankLootRuleType.DoubleValKeyLE: return Compare(VTankLootKeys.Double(view, q.Key(1)), v => v <= q.Double(0));
            case VTankLootRuleType.DoubleValKeyGE: return Compare(VTankLootKeys.Double(view, q.Key(1)), v => v >= q.Double(0));
            case VTankLootRuleType.ObjectClass: return Of((int)VTankLootKeys.ObjectClass(view) == q.Int(0));
            case VTankLootRuleType.SpellCountGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(view.SpellIds.Count >= q.Int(0));
            case VTankLootRuleType.SpellMatch:
            {
                if (unknown) return VTankMatch.NeedsAppraisal;
                var yes = q.Regex(0);
                var not = q.Regex(1);
                int n = view.Spells.Count(s => yes is not null && Safe(yes, s) && (not is null || !Safe(not, s)));
                return Of(n >= Math.Max(1, q.Int(2)));
            }
            case VTankLootRuleType.MinDamageGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(view.MinDamage >= q.Double(0));
            case VTankLootRuleType.CharacterSkillGE:
                return Of(Character?.Skill(q.Int(1), buffed: true) is int buffed && buffed >= q.Int(0));
            case VTankLootRuleType.CharacterBaseSkill:
                return Of(Character?.Skill(q.Int(0), buffed: false) is int b && b >= q.Int(1) && b <= q.Int(2));
            case VTankLootRuleType.CharacterMainPackEmptySlotsGE:
                return Of(Character is { } c1 && c1.MainPackFreeSlots >= q.Int(0));
            case VTankLootRuleType.CharacterLevelGE: return Of(Character is { } c2 && c2.Level >= q.Int(0));
            case VTankLootRuleType.CharacterLevelLE: return Of(Character is { } c3 && c3.Level <= q.Int(0));
            case VTankLootRuleType.BuffedMedianDamageGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.MedianDamage(view) >= q.Double(0));
            case VTankLootRuleType.BuffedLongValKeyGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.Long(view, q.Key(1)) >= q.Int(0));
            case VTankLootRuleType.BuffedDoubleValKeyGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.Double(view, q.Key(1)) >= q.Double(0) - 1e-9);
            case VTankLootRuleType.BuffedMissileDamageGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.MissileDamage(view) >= q.Double(0) - 1e-6);
            case VTankLootRuleType.CalcdBuffedTinkedDamageGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.TinkedDamage(view) >= q.Double(0) - 1e-6);
            case VTankLootRuleType.CalcedBuffedTinkedTargetMeleeGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.ReachesTargets(view, q.Double(0), q.Double(1), q.Double(2)));
            case VTankLootRuleType.TotalRatingsGE:
                if (unknown) return VTankMatch.NeedsAppraisal;
                return Of(VTankBuffedValues.TotalRatings(view) >= q.Int(0));
            case VTankLootRuleType.SlotExactPalette:
            {
                // The item's palette slot (its ObjDesc sub-palettes, in order) holds this palette.
                var palettes = view.Object.Appearance.SubPalettes;
                int slot = q.Int(0);
                return Of(slot >= 0 && slot < palettes.Count && (palettes[slot].PaletteId & 0x00FFFFFF) == (q.Key(1) & 0x00FFFFFF));
            }
            case VTankLootRuleType.AnySimilarColor: return Of(view.Object.Appearance.SubPalettes.Any(p => Similar(q, p)));
            case VTankLootRuleType.SimilarColorArmorType:
            {
                var palettes = view.Object.Appearance.SubPalettes;
                return Of(VTankColors.Group(q.Text(5)).Any(i => i >= 0 && i < palettes.Count && Similar(q, palettes[i])));
            }
            case VTankLootRuleType.SlotSimilarColor:
            {
                var palettes = view.Object.Appearance.SubPalettes;
                int slot = q.Int(5);
                return Of(slot >= 0 && slot < palettes.Count && Similar(q, palettes[slot]));
            }
            case VTankLootRuleType.DamagePercentGE: return VTankMatch.No; // as in VTClassic, which never says yes to it
            case VTankLootRuleType.DisabledRule: return VTankMatch.Yes;
            default: return VTankMatch.No;
        }
    }

    private bool Similar(VTankLootRequirement q, World.Appearance.SubPalette swap) =>
        VTankColors.Example(swap, Palettes) is { } color && VTankColors.Similar(q.Color, color, q.MaxHue, q.MaxSaturationValue);

    private static VTankMatch Compare<T>(T? value, Func<T, bool> test) where T : struct =>
        value is { } v ? Of(test(v)) : VTankMatch.NeedsAppraisal;

    private static bool Safe(Regex rx, string s)
    {
        try { return rx.IsMatch(s); }
        catch (RegexMatchTimeoutException) { return false; }
    }
}
