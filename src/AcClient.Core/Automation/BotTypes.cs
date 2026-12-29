namespace AcClient.Core.Automation;

/// <summary>
/// What the macro is doing (LifeTank's eMacroStates). One module owns each state; the engine
/// runs whichever module holds control.
/// </summary>
public enum MacroState
{
    Idle,
    Combat,
    Rebuff,
    BuddyRebuff,
    Healing,
    Restam,
    FellowHeal,
    Fletching,
    StickNav,
    FollowNav,
    Nav,
    FellowCommand,
    Loot,
    Salvage,
    LearnScrolls,
    Travel,
    Equipment,
    Craft,
}

/// <summary>How the macro runs (LifeTank's eMacroModes): normal hunting, buffing only, or only staying alive.</summary>
public enum MacroMode { Normal, Rebuff, Survive }

/// <summary>How the character fights (LifeTank's eMacroCombatType).</summary>
public enum CombatType { Caster, Archer, Melee }

/// <summary>One line in the macro's log.</summary>
public sealed record BotLogLine(DateTime Time, string Module, string Text, BotLogLevel Level);

public enum BotLogLevel { Info, Action, Warning, Error }

/// <summary>
/// Movement the macro asks of the character (navigation, closing on a target). Implemented by
/// the game client's own movement, so the character walks exactly as if a player steered it.
/// </summary>
public interface ISteering
{
    /// <summary>Face <paramref name="heading"/> (AC radians, clockwise from north) and, if <paramref name="run"/>, move forward.</summary>
    void Steer(float heading, bool run);
    /// <summary>Stop moving and turning.</summary>
    void Stop();
    /// <summary>True while the macro is steering.</summary>
    bool IsSteering { get; }
}

/// <summary>Steering that does nothing: until the client provides one, modules that move simply can't.</summary>
public sealed class NullSteering : ISteering
{
    public void Steer(float heading, bool run) { }
    public void Stop() { }
    public bool IsSteering => false;
}
