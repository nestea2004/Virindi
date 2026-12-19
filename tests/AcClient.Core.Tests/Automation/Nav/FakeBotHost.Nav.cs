using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation;

/// <summary>The navigation part of the pretend game: the player's position is the fake player's, and jumps and sidesteps are recorded.</summary>
public sealed partial class FakeBotHost
{
    public Position? NavPosition => Player?.Position;
    public bool NavPlayerControlling { get; set; }
    public bool NavTeleporting { get; set; }
    public int NavStrafeDirection { get; private set; }
    public void NavJump(float power) { LastJumpPower = power; Sent.Add("Jump"); }
    public void NavChat(string text) => Sent.Add($"Chat {text}");
    /// <summary>The power of the last jump.</summary>
    public float? LastJumpPower { get; private set; }
    public void NavStrafe(int direction)
    {
        NavStrafeDirection = direction;
        Sent.Add($"Strafe {direction}");
    }

    public void NavHold(int forward, int turn) => Held = (forward, turn);
    /// <summary>The keys held through <see cref="NavHold"/>.</summary>
    public (int Forward, int Turn) Held { get; private set; }

    /// <summary>Puts the player at <paramref name="p"/>.</summary>
    public void PlacePlayer(Position p) => Player!.Position = p;
}
