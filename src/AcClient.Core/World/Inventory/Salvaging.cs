using System.Globalization;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World.Appraisal;

namespace AcClient.Core.World.Inventory;

/// <summary>What salvaging gave for one material.</summary>
public sealed record SalvageYield(int Material, double Workmanship, int Units);

/// <summary>
/// Salvaging by hand with the Ust: what may go in, the message that salvages it, and the
/// server's answer. The macro's own salvager is <c>Automation.Loot.SalvageModule</c>.
/// </summary>
public static class Salvaging
{
    public const uint SalvageAction = 0x027D, ResultEvent = 0x02B4;
    /// <summary>The Ust's weenie class: the only tool the server salvages with.</summary>
    public const uint UstClass = 20646;
    public const int BagSize = 100;

    public static bool IsUst(WorldObject item) => item.WeenieClassId == UstClass;

    public static bool IsBag(WorldObject item) => (item.Type & ItemType.TinkeringMaterial) != 0;

    /// <summary>
    /// Why an item can't be salvaged, in a few words; null when it can. The server skips items
    /// with no material or workmanship, and only takes them from your packs.
    /// </summary>
    public static string? Refusal(WorldObject item, bool carried)
    {
        if (!carried) return "Only items in your packs can be salvaged.";
        if (item.WielderId != 0 || item.Details.CurrentWieldedLocation != EquipMask.None) return $"Take off the {item.Name} first.";
        if (item.Details.MaterialType == 0 || item.Details.Workmanship is not > 0) return $"The {item.Name} can't be salvaged.";
        if (IsBag(item) && (item.Details.Structure ?? 0) >= BagSize) return $"That bag of {Material(item)} is already full.";
        return null;
    }

    public static string Material(WorldObject item) => AppraisalText.MaterialName((int)item.Details.MaterialType);

    /// <summary>What is in the Ust, a line per material: "Oak: 2 items, 1 bag (45 units), workmanship 6.5".</summary>
    public static IReadOnlyList<string> Summary(IEnumerable<WorldObject> items) =>
        items.GroupBy(Material).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            int bags = g.Count(IsBag), things = g.Count() - bags, units = g.Where(IsBag).Sum(b => b.Details.Structure ?? 0);
            var parts = new List<string>();
            if (things > 0) parts.Add(things == 1 ? "1 item" : $"{things} items");
            if (bags > 0) parts.Add($"{(bags == 1 ? "1 bag" : $"{bags} bags")} ({units} units)");
            var work = g.Select(i => i.Details.Workmanship ?? 0).ToList();
            float low = work.Min(), high = work.Max();
            parts.Add(high - low < 0.05f ? $"workmanship {Number(low)}" : $"workmanship {Number(low)} to {Number(high)}");
            return $"{g.Key}: {string.Join(", ", parts)}";
        }).ToList();

    private static string Number(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    public static GameMessage Salvage(uint seq, uint ust, IReadOnlyCollection<uint> items) =>
        ClientMessages.GameAction(seq, (GameActionType)SalvageAction, w =>
        {
            w.Write(ust).Write((uint)items.Count);
            foreach (uint item in items) w.Write(item);
        });

    /// <summary>The chat lines for the server's answer, in the retail client's words.</summary>
    public static IReadOnlyList<string> ReadResult(ref PacketReader r)
    {
        uint skill = r.ReadUInt32();
        int refused = r.ReadInt32();
        for (int i = 0; i < refused; i++) r.ReadUInt32();
        int count = r.ReadInt32();
        var yields = new List<SalvageYield>();
        for (int i = 0; i < count; i++) yields.Add(new((int)r.ReadUInt32(), r.ReadDouble(), (int)r.ReadUInt32()));
        int bonus = r.ReadInt32();
        var lines = yields.Select(y =>
            $"You obtain {y.Units} {AppraisalText.MaterialName(y.Material)} (ws {y.Workmanship.ToString("0.00", CultureInfo.InvariantCulture)}) using your knowledge of {AppraisalText.SkillName(skill) ?? "tinkering"}.").ToList();
        if (bonus > 0 && lines.Count > 0) lines.Add($"Your augmentation has given you a return bonus of {bonus}%!");
        return lines;
    }
}
