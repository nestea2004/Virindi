using AcClient.Core.World;

namespace AcClient.Core.Tests.Automation;

/// <summary>The Mag-Tools tracker members of the fake game.</summary>
public sealed partial class FakeBotHost
{
    public string? MagToolsDataFolder { get; set; }
    public string MagToolsServer { get; set; } = "Test Server";
    public event Action<WorldObject>? MagToolsObjectMoved;

    /// <summary>A position update for an object.</summary>
    public void Move(WorldObject o, Position p)
    {
        o.Position = p;
        MagToolsObjectMoved?.Invoke(o);
    }
}
