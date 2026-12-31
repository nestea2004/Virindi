namespace AcClient.Core.World.Movement;

/// <summary>
/// AC's movement speeds. The animation speeds are the ones the server's physics uses, so local
/// prediction lands where the server expects: running is <see cref="RunAnimSpeed"/> times the
/// run rate, walking <see cref="WalkAnimSpeed"/>, and so on.
/// </summary>
public static class MotionSpeeds
{
    public const float RunAnimSpeed = 4.0f;       // m/s at run rate 1
    public const float WalkAnimSpeed = 3.12f;     // m/s
    public const float SidestepAnimSpeed = 1.25f; // m/s at sidestep rate 1
    public const float SidestepFactor = 0.5f;
    public const float MaxSidestepRate = 3.0f;
    public const float BackwardsFactor = 0.65f;
    public const float RunTurnFactor = 1.5f;
    public const float TurnRate = MathF.PI / 2;   // rad/s at turn speed 1 (the human turn cycle itself turns 1.5, TurnCycleRate)
    public const float Gravity = 9.8f;            // m/s², downward

    // How far the human cycles (motion table 0x09000001, NonCombat) carry the body per second at
    // speed 1, from their animations' root offsets: what the feet show. Run matches the physics
    // speed exactly; walking and sidestepping cover less ground than the server's figures above.
    public const float RunCycleSpeed = 4.0f;      // 3.2 m per 24 frames at 30 fps
    public const float WalkCycleSpeed = 2.6017f;  // 1.4 m per 36 frames at 66.9 fps
    public const float SidestepCycleSpeed = 1.2f; // 1 m per 25 frames at 30 fps
    public const float TurnCycleRate = 1.5f;      // rad/s: the TurnRight cycle's omega

    /// <summary>
    /// The motion to animate for keys reported as <paramref name="raw"/> (our own character), as
    /// the server interprets them (WalkForward held with Run becomes RunForward, backwards and
    /// left motions become their mirror at a negative speed) with each speed chosen so the
    /// cycle's root motion equals the speed <see cref="Forward"/>, <see cref="Sidestep"/> and
    /// <see cref="Turn"/> move the prediction at: the feet keep pace with the ground at any run rate.
    /// </summary>
    public static MotionState AnimationState(Messages.RawMotionState raw, float runRate)
    {
        bool running = raw.CurrentHoldKey == Messages.HoldKey.Run;
        int forward = raw.ForwardCommand switch { Messages.MotionCommands.WalkForward or Messages.MotionCommands.RunForward => 1, Messages.MotionCommands.WalkBackwards => -1, _ => 0 };
        int side = raw.SideStepCommand switch { Messages.MotionCommands.SideStepRight => 1, Messages.MotionCommands.SideStepLeft => -1, _ => 0 };
        int turn = raw.TurnCommand switch { Messages.MotionCommands.TurnRight => 1, Messages.MotionCommands.TurnLeft => -1, _ => 0 };

        var state = new MotionState { Stance = raw.Stance };
        if (forward != 0)
        {
            float v = Forward(forward, running, runRate);
            state = forward > 0 && running
                ? state with { ForwardCommand = Messages.MotionCommands.RunForward, ForwardSpeed = v / RunCycleSpeed }
                : state with { ForwardCommand = Messages.MotionCommands.WalkForward, ForwardSpeed = v / WalkCycleSpeed };
        }
        // A held emote (kneeling, saluting; ATOYOT alone is of class 0x42), or resting (sitting, lying down).
        if (forward == 0 && (raw.ForwardCommand >> 24 is 0x42 or 0x43 || Social.GameCommands.IsResting(raw.ForwardCommand))) state = state with { ForwardCommand = raw.ForwardCommand };
        if (side != 0) state = state with { SideStepCommand = Messages.MotionCommands.SideStepRight, SideStepSpeed = Sidestep(side, running, runRate) / SidestepCycleSpeed };
        if (turn != 0) state = state with { TurnCommand = Messages.MotionCommands.TurnRight, TurnSpeed = Turn(turn, running) / TurnCycleRate };
        return state;
    }

    /// <summary>Run rate for a character with an assumed run skill of 300 and no burden (about 10.6 m/s).</summary>
    public static readonly float DefaultRunRate = RunRate(300);

    /// <summary>
    /// The run rate (a multiplier on <see cref="RunAnimSpeed"/>) for a run skill, unburdened:
    /// (skill / (skill + 200) * 11 + 4) / 4, capped at 4.5 from skill 800.
    /// </summary>
    public static float RunRate(int runSkill, float burdenFactor = 1f)
    {
        if (runSkill >= 800) return 18f / 4f;
        if (runSkill < 0) runSkill = 0;
        return (burdenFactor * (runSkill / (runSkill + 200f) * 11f) + 4f) / 4f;
    }

    /// <summary>The least a jump rises, however weak or burdened.</summary>
    public const float LeastJumpHeight = 0.35f;

    /// <summary>Jump height in metres for a jump skill (buffs included), power 0..1 and <see cref="BurdenFactor"/>.</summary>
    public static float JumpHeight(int jumpSkill, float extent, float burdenFactor = 1f) =>
        Math.Max(LeastJumpHeight, burdenFactor * (Math.Max(jumpSkill, 0) / (Math.Max(jumpSkill, 0) + 1300f) * 22.2f + 0.05f) * Math.Clamp(extent, 0f, 1f));

    /// <summary>What a load (1 = 100% of capacity) leaves of running and jumping: all up to 100%, nothing from 200%.</summary>
    public static float BurdenFactor(double load) => (float)Math.Clamp(2 - load, 0, 1);

    /// <summary>Forward (or, negative, backward) speed in m/s.</summary>
    public static float Forward(int direction, bool running, float runRate)
    {
        if (direction > 0) return running ? RunAnimSpeed * runRate : WalkAnimSpeed;
        if (direction < 0) return -WalkAnimSpeed * BackwardsFactor * (running ? runRate : 1f);
        return 0;
    }

    /// <summary>Sidestep speed in m/s, positive to the right.</summary>
    public static float Sidestep(int direction, bool running, float runRate)
    {
        if (direction == 0) return 0;
        float rate = Math.Min((running ? runRate : 1f) * WalkAnimSpeed / SidestepAnimSpeed * SidestepFactor, MaxSidestepRate);
        return Math.Sign(direction) * SidestepAnimSpeed * rate;
    }

    /// <summary>Turn rate in rad/s, positive clockwise (to the right).</summary>
    public static float Turn(int direction, bool running) =>
        Math.Sign(direction) * TurnRate * (running ? RunTurnFactor : 1f);
}
