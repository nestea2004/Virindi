using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.Loot;

/// <summary>
/// LifeTank's TapersCount / PlatsCount / ArrowsCount: how many prismatic tapers, platinum scarabs
/// and arrows the macro used up, and per hour. Counted from what is carried going down while the
/// macro runs (LifeTank counted chat lines and shots).
/// </summary>
public sealed class SupplyCounterModule : BotModule
{
    public override string Name => "Supplies";
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;

    public const string Taper = "Prismatic Taper", Plat = "Platinum Scarab";

    private DateTime _nextLook;
    private TimeSpan _running;
    private DateTime _lastTick;
    private int? _tapers, _plats, _arrows;

    public int TapersCount { get; private set; }
    public int PlatsCount { get; private set; }
    public int ArrowsCount { get; private set; }
    public TimeSpan TimeSpent => _running;

    public double TapersHour => PerHour(TapersCount);
    public double PlatsHour => PerHour(PlatsCount);
    public double ArrowsHour => PerHour(ArrowsCount);

    private double PerHour(int n) => _running.TotalSeconds <= 0 ? 0 : n / _running.TotalSeconds * 3600;

    /// <summary>LifeTank's ResetXpStats, for these counters.</summary>
    public void Reset()
    {
        TapersCount = PlatsCount = ArrowsCount = 0;
        _running = TimeSpan.Zero;
    }

    public override void Background(BotContext ctx)
    {
        // Only called while the macro runs: the time between calls is running time (capped, so a pause doesn't count).
        if (_lastTick != default)
        {
            var step = ctx.Now - _lastTick;
            if (step > TimeSpan.Zero && step < TimeSpan.FromSeconds(2)) _running += step;
        }
        _lastTick = ctx.Now;
        if (ctx.Now < _nextLook) return;
        _nextLook = ctx.Now + TimeSpan.FromSeconds(1);

        var carried = ctx.Host.LootCarried();
        int Count(string name) => carried.Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).Sum(o => Math.Max(1, o.Details.StackSize ?? 1));
        int tapers = Count(Taper), plats = Count(Plat);
        var ammo = ctx.Host.LootEquipped.FirstOrDefault(e => (e.Location & EquipMask.MissileAmmo) != 0).Item;
        int arrows = ammo is null ? 0 : Count(ammo.Name);

        TapersCount += Used(ref _tapers, tapers);
        PlatsCount += Used(ref _plats, plats);
        ArrowsCount += Used(ref _arrows, arrows);
    }

    /// <summary>How many fewer than last time (0 when there are more: picked up, bought, fletched).</summary>
    private static int Used(ref int? last, int now)
    {
        int used = last is int l && now < l ? l - now : 0;
        last = now;
        return used;
    }
}
