using AcClient.Core.World.Appraisal;

namespace AcClient.Core.World.Inventory;

/// <summary>
/// Which carried items have reached their maximum level (<see cref="ItemLevel"/>), for the mark on
/// their icons. Only an appraisal says so, so this also picks what to ask the server about: worn
/// things first, then Aetheria and cloaks, then the other gear, each once; worn things still
/// earning are asked about again now and then.
/// </summary>
public sealed class MaxedItems
{
    private const double Retry = 30, Again = 60;
    private const int MostTries = 3;
    private const EquipMask Levelling = EquipMask.Cloak | EquipMask.SigilOne | EquipMask.SigilTwo | EquipMask.SigilThree;

    private sealed class Seen
    {
        public bool Answered, Earning, Max;
        public double Asked = double.NegativeInfinity;
        public int Tries;
    }

    private readonly Dictionary<uint, Seen> _seen = new();

    public bool Has(uint item) => _seen.TryGetValue(item, out var s) && s.Max;

    /// <summary>
    /// Takes in what is known now. Returns whether a mark changed; <paramref name="ask"/> is the one item
    /// to appraise next, or 0. An answer is remembered after the client forgets the appraisal (it does
    /// when an item is put on or away), so marks don't come and go.
    /// </summary>
    public bool Update(IEnumerable<WorldObject> carried, Func<uint, ItemAppraisal?> appraisal, double now, out uint ask)
    {
        bool changed = false;
        ask = 0;
        int best = int.MaxValue;
        foreach (var item in carried)
        {
            var goes = item.Details.ValidLocations;
            if (goes == EquipMask.None || goes == EquipMask.MissileAmmo) continue;
            if (!_seen.TryGetValue(item.Guid, out var s)) _seen[item.Guid] = s = new Seen();
            if (appraisal(item.Guid) is { Success: true } a)
            {
                var level = ItemLevel.Of(a);
                bool max = level is { IsMax: true };
                changed |= max != s.Max;
                (s.Answered, s.Earning, s.Max) = (true, level is { IsMax: false }, max);
            }
            bool worn = item.Details.CurrentWieldedLocation != EquipMask.None;
            bool due = s.Answered ? s.Earning && worn && now - s.Asked >= Again : s.Tries < MostTries && now - s.Asked >= Retry;
            int rank = (s.Answered ? 4 : 0) + (worn ? 0 : (goes & Levelling) != 0 ? 1 : 2);
            if (due && rank < best) (best, ask) = (rank, item.Guid);
        }
        if (ask != 0)
        {
            var s = _seen[ask];
            s.Asked = now;
            s.Tries++;
        }
        return changed;
    }
}
