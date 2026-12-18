using AcClient.Core.Dat.Spells;

namespace AcClient.Core.World.Combat;

/// <summary>Where the cast the client last sent stands, for a casting bar.</summary>
public enum CastPhase
{
    /// <summary>Nothing being cast (or the last cast's answer never came).</summary>
    Idle,
    /// <summary>Sent; the server has not said how it went.</summary>
    Casting,
    /// <summary>The server reported the spell cast (a "You cast ..." notice or a clean UseDone).</summary>
    Succeeded,
    /// <summary>The server reported a failure: see <see cref="CastTracker.Failure"/>.</summary>
    Failed,
}

/// <summary>Why a cast failed, from the WeenieError the server ended it with or the notice it sent.</summary>
public enum CastFailure
{
    None,
    Fizzled,
    NotEnoughMana,
    MissingComponents,
    OutOfRange,
    TargetMissing,
    /// <summary>Movement (or something else) broke the cast off.</summary>
    Interrupted,
    /// <summary>Still busy with something else.</summary>
    Busy,
    /// <summary>Not in a stance that can cast ("You are unprepared to cast a spell").</summary>
    NotReady,
    /// <summary>Cannot be cast indoors / outdoors here.</summary>
    WrongPlace,
    /// <summary>The spell went off but the target resisted it.</summary>
    Resisted,
    /// <summary>Any other failure.</summary>
    Failed,
}

/// <summary>
/// Follows one spell cast from the moment the client sends it to the server's answer, so a
/// WoW-style casting bar can fill, then flash success or failure. AC tells the client nothing
/// about cast time up front: the bar fills over an <see cref="EstimateSeconds">estimate</see> and
/// waits just short of full until the server answers. The answer is a UseDone (WeenieError code,
/// 0 for success, which ACE sends once the cast and its recovery are over), and often an earlier
/// notice: "You cast ..." on success, "Your spell fizzled." and similar on failure, which the bar
/// shows at once. Plain state, no threads: the caller feeds it events on one thread.
/// </summary>
public sealed class CastTracker
{
    /// <summary>The longest the fill waits short of full before the answer comes.</summary>
    public const double HoldFraction = 0.95;

    /// <summary>Extra seconds past the estimate before giving up on an answer.</summary>
    public const double AnswerGrace = 3.0;

    /// <summary>Shortest wait for an answer, whatever the estimate.</summary>
    public const double MinimumTimeout = 4.0;

    public CastPhase Phase { get; private set; }
    public CastFailure Failure { get; private set; }

    /// <summary>What the server said when it failed (or a short reason when it only sent a code).</summary>
    public string FailureText { get; private set; } = "";

    public uint SpellId { get; private set; }
    public string SpellName { get; private set; } = "";

    /// <summary>Seconds since the cast was sent.</summary>
    public double Elapsed { get; private set; }

    /// <summary>The estimated cast time the bar fills over.</summary>
    public double Expected { get; private set; }

    /// <summary>Seconds since <see cref="Phase"/> became Succeeded or Failed (0 before).</summary>
    public double SinceOutcome { get; private set; }

    /// <summary>True from sending until the server's UseDone (or the timeout): another cast would be refused as busy.</summary>
    public bool Awaiting { get; private set; }

    /// <summary>The fill, 0..1: the estimate's share, held just short of full until the answer; full once it succeeded.</summary>
    public double Progress => Phase switch
    {
        CastPhase.Casting => Expected <= 0 ? HoldFraction : Math.Min(Elapsed / Expected, HoldFraction),
        CastPhase.Succeeded => 1,
        CastPhase.Failed => _progressAtOutcome,
        _ => 0,
    };

    /// <summary>Estimated seconds left, never below zero.</summary>
    public double Remaining => Math.Max(0, Expected - Elapsed);

    private double _progressAtOutcome;

    /// <summary>A cast was sent.</summary>
    public void Begin(uint spellId, string spellName, double expectedSeconds)
    {
        SpellId = spellId;
        SpellName = spellName;
        Expected = Math.Max(0, expectedSeconds);
        Elapsed = 0;
        SinceOutcome = 0;
        Phase = CastPhase.Casting;
        Failure = CastFailure.None;
        FailureText = "";
        Awaiting = true;
    }

    /// <summary>Advances the clocks; gives up waiting once the answer is well overdue.</summary>
    public void Tick(double seconds)
    {
        if (Phase == CastPhase.Idle) return;
        Elapsed += seconds;
        if (Phase is CastPhase.Succeeded or CastPhase.Failed) SinceOutcome += seconds;
        if (Awaiting && Elapsed > Math.Max(MinimumTimeout, Expected + AnswerGrace))
        {
            Awaiting = false;
            if (Phase == CastPhase.Casting) Phase = CastPhase.Idle; // no answer: say nothing either way
        }
    }

    /// <summary>
    /// The server ended a use (UseDone). Settles the cast if no notice has; true if a cast was
    /// waiting for it.
    /// </summary>
    public bool OnUseDone(uint error)
    {
        if (!Awaiting) return false;
        Awaiting = false;
        if (Phase != CastPhase.Casting) return true;
        var failure = FailureOf(error);
        if (failure == CastFailure.None) Succeed();
        else Fail(failure, Interaction.WeenieErrors.Describe(error) ?? "");
        return true;
    }

    /// <summary>
    /// A chat or system notice arrived while casting. Settles the cast when it is one the server
    /// sends about casts; true if it was.
    /// </summary>
    public bool OnNotice(string text)
    {
        if (Phase != CastPhase.Casting) return false;
        var failure = FailureOf(text);
        if (failure != CastFailure.None)
        {
            Fail(failure, text);
            return true;
        }
        if (IsSuccessNotice(text))
        {
            Succeed();
            return true;
        }
        return false;
    }

    /// <summary>Forgets the cast (e.g. the client could not send it after all).</summary>
    public void Reset()
    {
        Phase = CastPhase.Idle;
        Awaiting = false;
        Failure = CastFailure.None;
        FailureText = "";
    }

    private void Succeed()
    {
        Phase = CastPhase.Succeeded;
        SinceOutcome = 0;
    }

    private void Fail(CastFailure failure, string text)
    {
        _progressAtOutcome = Progress;
        Phase = CastPhase.Failed;
        Failure = failure;
        FailureText = text;
        SinceOutcome = 0;
    }

    // ------------------------------------------------------------------ classification

    /// <summary>The failure a UseDone / WeenieError code means for a cast; None for 0 and for codes that are not about casting.</summary>
    public static CastFailure FailureOf(uint error) => error switch
    {
        0 => CastFailure.None,
        0x001D => CastFailure.Busy,              // YoureTooBusy
        0x0036 => CastFailure.Interrupted,       // ActionCancelled
        0x0400 => CastFailure.MissingComponents, // YouDontHaveAllTheComponents
        0x0401 => CastFailure.NotEnoughMana,     // YouDontHaveEnoughManaToCast
        0x0402 => CastFailure.Fizzled,           // YourSpellFizzled
        0x0403 => CastFailure.TargetMissing,     // YourSpellTargetIsMissing
        0x0404 => CastFailure.Failed,            // YourProjectileSpellMislaunched
        0x0406 => CastFailure.OutOfRange,        // YourSpellTargetIsOutOfRange
        0x0407 or 0x0408 => CastFailure.WrongPlace, // cannot be cast outside / inside
        0x0409 => CastFailure.Failed,            // YourSpellFailed
        0x040A => CastFailure.NotReady,          // YouAreUnpreparedToCastASpell
        0x042C => CastFailure.TargetMissing,     // You don't have a target
        _ => CastFailure.Failed,
    };

    /// <summary>The failure a notice describes, or None when it is not a cast failure.</summary>
    public static CastFailure FailureOf(string text)
    {
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("fizzle")) return CastFailure.Fizzled;
        if (Has("enough mana")) return CastFailure.NotEnoughMana;
        if (Has("components for this spell") || Has("all the components")) return CastFailure.MissingComponents;
        if (Has("out of range")) return CastFailure.OutOfRange;
        if (Has("target is missing")) return CastFailure.TargetMissing;
        if (Has("disrupted") || Has("interrupted")) return CastFailure.Interrupted;
        if (Has("unprepared to cast")) return CastFailure.NotReady;
        if (Has("cannot be cast inside") || Has("cannot be cast outside")) return CastFailure.WrongPlace;
        if (Has("resists your spell") || Has("fail to affect")) return CastFailure.Resisted;
        if (Has("your spell failed") || Has("mislaunched")) return CastFailure.Failed;
        if (text.Equals("You're too busy!", StringComparison.OrdinalIgnoreCase)) return CastFailure.Busy;
        return CastFailure.None;
    }

    /// <summary>ACE's notices for a spell that went off: "You cast Strength Self I on yourself", "You cast Heal Self ...".</summary>
    public static bool IsSuccessNotice(string text) => text.StartsWith("You cast ", StringComparison.OrdinalIgnoreCase);

    /// <summary>A failure's caption for the casting bar ("Fizzled", "Not enough mana").</summary>
    public static string Caption(CastFailure failure) => failure switch
    {
        CastFailure.Fizzled => "Fizzled",
        CastFailure.NotEnoughMana => "Not enough mana",
        CastFailure.MissingComponents => "Missing components",
        CastFailure.OutOfRange => "Out of range",
        CastFailure.TargetMissing => "No target",
        CastFailure.Interrupted => "Interrupted",
        CastFailure.Busy => "Too busy",
        CastFailure.NotReady => "Not ready to cast",
        CastFailure.WrongPlace => "Can't cast here",
        CastFailure.Resisted => "Resisted",
        CastFailure.None => "",
        _ => "Failed",
    };

    // ------------------------------------------------------------------ estimate

    /// <summary>
    /// A rough cast time for the bar to fill over. AC's cast is the spell's gestures: a short cast
    /// motion, plus wind-up gestures that grow with the spell's level (one more about every level
    /// from II); "fast cast" spells skip the wind-up. The server's own timing varies with speed and
    /// animation, so this is an estimate: the bar holds near full until the server answers.
    /// </summary>
    public static double EstimateSeconds(SpellInfo? spell)
    {
        if (spell is null) return 1.5;
        if ((spell.Flags & SpellFlags.FastCast) != 0) return 0.8;
        int level = Math.Clamp(spell.Level, 1, 8);
        return 1.1 + 0.3 * (level - 1);
    }
}
