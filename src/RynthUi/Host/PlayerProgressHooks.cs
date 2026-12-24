using System.Threading;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// The Skills panel's player progress. RynthCore reads it from acclient.exe; Virindi fills it from its own
/// character sheet (RynthUi.ReadProgress), on the main thread, while the panel draws.
/// </summary>
internal static class PlayerProgressHooks
{
    private const int RefreshMs = 500, WantWindowMs = 2000, SlowRefreshMs = 2000, SlowWantWindowMs = 5000;

    // StatMod type flags (ACE EnchantmentTypeFlags) that mark a buff on a stat.
    internal const uint ModAttribute = 0x1, ModSecondAttribute = 0x2, ModSkill = 0x10;
    internal const uint ModMultiplicative = 0x4000, ModAdditive = 0x8000, ModVitae = 0x800000;

    private static long _wantedUntilMs, _slowWantedUntilMs, _nextReadMs, _lastReadMs;
    private static int _version;
    private static PlayerProgress? _published;
    private static readonly PlayerProgress Work = new();

    public static void Want() => Volatile.Write(ref _wantedUntilMs, Environment.TickCount64 + WantWindowMs);
    public static void WantSlow() => Volatile.Write(ref _slowWantedUntilMs, Environment.TickCount64 + SlowWantWindowMs);
    public static void RefreshSoon() => Volatile.Write(ref _nextReadMs, 0);
    public static long LastReadMs => Volatile.Read(ref _lastReadMs);
    public static PlayerProgress? Current => Volatile.Read(ref _published);

    /// <summary>Main thread, each frame: reads when wanted and due; publishes only a changed result.</summary>
    internal static void Prefetch()
    {
        long now = Environment.TickCount64;
        bool panel = now <= Volatile.Read(ref _wantedUntilMs);
        if ((!panel && now > Volatile.Read(ref _slowWantedUntilMs)) || now < Volatile.Read(ref _nextReadMs)) return;
        Volatile.Write(ref _nextReadMs, now + (panel ? RefreshMs : SlowRefreshMs));
        Work.Clear();
        if (RynthUi.ReadProgress?.Invoke(Work) != true) return;
        PlayerProgress? current = Volatile.Read(ref _published);
        if (current == null || !current.SameAs(Work))
        {
            var snapshot = new PlayerProgress();
            snapshot.CopyFrom(Work);
            snapshot.Version = ++_version;
            Volatile.Write(ref _published, snapshot);
        }
        Volatile.Write(ref _lastReadMs, Environment.TickCount64);
    }

    /// <summary>Plugins unloaded or logged out: nothing kept.</summary>
    internal static void Reset() => Volatile.Write(ref _published, null);
}

/// <summary>Spending XP and skill credits: RynthCore through acclient.exe's senders, Virindi through its own (RynthUi.Train).</summary>
internal static class PlayerTraining
{
    internal enum TrainKind : uint { Attribute = 1, Vital = 2, Skill = 3, TrainWithCredits = 4 }

    public static bool Available => RynthUi.Train != null;
    public static bool TrainAvailable => RynthUi.Train != null;

    /// <summary>Attribute 1..6, vital 1/3/5 (its maximum), or skill; the amount is XP (skill credits for TrainWithCredits).</summary>
    public static bool Raise(TrainKind kind, uint stype, uint xp, bool defer = false)
    {
        if (xp == 0 || RynthUi.Train is not { } train) return false;
        bool sent = train((int)kind, stype, xp);
        PlayerProgressHooks.RefreshSoon();
        return sent;
    }

    public static bool TrainSkill(uint stype, uint credits, bool defer = false) => Raise(TrainKind.TrainWithCredits, stype, credits, defer);
}

/// <summary>The clock buff expiries are on: Virindi gives the seconds left, so the panel's own clock serves.</summary>
internal static class TimeSyncHooks
{
    public static double GetCurrentServerTime() => Environment.TickCount64 / 1000.0;
}
