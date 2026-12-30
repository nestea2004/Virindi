using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AcClient.Core.World.Character;
using AcClient.Core.World.Combat;

namespace AcClient.Core.Plugins.Rynth;

// The character's attributes, vitals and skills with what raising them costs (v79). To read only: plugins
// can't spend the player's experience or skill credits here.
internal static unsafe partial class RynthCalls
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct TrainingInfoNative
    {
        public uint Size, Flags, Version, AgeMs;
        public long UnassignedXp, TotalXp;
        public int Level, SkillCredits, Entries, StaleAfterMs;
        public fixed uint Reserved[4];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct TrainingEntryNative
    {
        public uint Kind, Stype, Class, Ranks, XpSpent, Innate;
        public int Base, Buffed;
        public long CostOne, CostTen;
        public int RanksLeft, Affordable, TrainCredits;
        public uint Flags;
    }

    private static void Training(ref RynthApiTable t)
    {
        t.GetTrainingInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<TrainingInfoNative*, TrainingEntryNative*, int, int>)&GetTrainingInfo;
        t.RaiseFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, uint, long, long*, int>)&Raise;
        t.TrainSkillFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int>)&TrainSkill;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Raise(uint kind, uint stat, uint ranks, long expected, long* sent)
    {
        if (sent != null) *sent = 0;
        return 0; // unavailable
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int TrainSkill(uint skill, int credits) => 0; // unavailable

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GetTrainingInfo(TrainingInfoNative* to, TrainingEntryNative* entries, int max) => Ask(0, g =>
    {
        if (to == null || to->Size < 8) return 0;
        uint size = Math.Min(to->Size, (uint)sizeof(TrainingInfoNative));
        var info = new TrainingInfoNative { Size = size, AgeMs = uint.MaxValue, UnassignedXp = -1, TotalXp = -1, SkillCredits = -1 };
        var all = new List<TrainingEntryNative>();
        if (g.Character?.Invoke() is { Stats: { Loaded: true } stats } c)
        {
            lock (stats.SyncRoot) all = Entries(stats, c.Rules, c.Sheet, c.Spells);
            info.Flags = 1u | 8u | (c.Rules is null ? 0 : 16u); // in the world, numbers read, tables loaded
            info.AgeMs = 0;
            info.StaleAfterMs = 10_000;
            (info.UnassignedXp, info.TotalXp, info.Level, info.SkillCredits, info.Entries) = (stats.UnassignedXp, stats.TotalXp, stats.Level, stats.SkillCredits, all.Count);
            var version = new HashCode();
            version.Add(stats.UnassignedXp); version.Add(stats.TotalXp); version.Add(stats.Level); version.Add(stats.SkillCredits);
            version.AddBytes(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(all)));
            info.Version = (uint)version.ToHashCode();
        }
        Buffer.MemoryCopy(&info, to, size, size);
        if (entries != null)
            for (int i = 0; i < Math.Min(max, all.Count); i++) entries[i] = all[i];
        return all.Count;
    });

    private static List<TrainingEntryNative> Entries(CharacterStats c, CharacterRules? rules, World.CharacterSheet sheet, EnchantmentRegistry spells)
    {
        const uint raisable = 1, top = 2, untrainedUse = 4, trainable = 8;
        var all = new List<TrainingEntryNative>();
        TrainingEntryNative Entry(uint kind, uint id, uint ranks, uint spent, uint innate, uint @base, long buffed, IReadOnlyList<uint>? table)
        {
            int left = table is null ? 0 : Math.Max(0, table.Count - 1 - (int)ranks);
            return new()
            {
                Kind = kind, Stype = id, Ranks = ranks, XpSpent = spent, Innate = innate, Base = (int)@base, Buffed = (int)buffed, RanksLeft = left,
                CostOne = XpTable.Cost(table, ranks, spent) ?? -1L,
                CostTen = left >= 10 ? XpTable.Cost(table, ranks, spent, 10) ?? -1L : -1,
                Affordable = XpTable.Affordable(table, ranks, spent, c.UnassignedXp, left).Ranks,
                Flags = left > 0 ? raisable : table is null ? 0 : top,
            };
        }
        foreach (var a in c.Attributes)
            all.Add(Entry(1, (uint)a.Id, a.Ranks, a.XpSpent, a.Start, a.Base, BuffedSkills.Attribute(c, a.Id, spells), rules?.Xp.Attribute));
        var vitals = BuffedVitals.Of(sheet, spells);
        foreach (var v in c.Vitals)
            all.Add(Entry(2, (uint)v.Id, v.Ranks, v.XpSpent, v.Start, c.VitalMax(v.Id), vitals[((int)v.Id - 1) / 2].Max, rules?.Xp.Vital));
        foreach (var s in c.Skills.Values.OrderBy(s => s.Id))
        {
            var info = rules?.Skill(s.Id);
            var e = Entry(3, s.Id, s.Ranks, s.XpSpent, s.InitLevel, c.SkillBase(s.Id, info), BuffedSkills.Skill(c, s.Id, info, spells), rules?.Xp.SkillTable(s.Training));
            e.Class = (uint)s.Training;
            e.TrainCredits = rules?.TrainCost(s) ?? 0;
            if (info?.UsableUntrained == true) e.Flags |= untrainedUse;
            if (e.TrainCredits > 0) e.Flags |= trainable;
            all.Add(e);
        }
        return all;
    }
}
