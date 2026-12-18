using AcClient.Core.World;

namespace AcClient.Core.Automation
{
    /// <summary>What Mag-Tools' trackers (inventory, corpses, players, item info) need of the game.</summary>
    public partial interface IBotHost
    {
        /// <summary>
        /// Where the trackers keep their files (corpses per character, players per server, inventory
        /// exports): a folder set by the front end, or null to keep nothing on disk.
        /// </summary>
        string? MagToolsDataFolder { get; }

        /// <summary>The world's name (from the server's ServerName message), "" before it arrived.</summary>
        string MagToolsServer { get; }

        /// <summary>An object moved (a position update).</summary>
        event Action<WorldObject>? MagToolsObjectMoved;
    }

    public sealed partial class GameClientBotHost
    {
        public string? MagToolsDataFolder { get; set; }

        public string MagToolsServer => Client.Server?.Name ?? "";

        private Action<WorldObject>? _magToolsMoved;
        private bool _magToolsMovedHooked;

        public event Action<WorldObject>? MagToolsObjectMoved
        {
            add
            {
                if (!_magToolsMovedHooked)
                {
                    _magToolsMovedHooked = true;
                    Client.ObjectMoved += o => Post(() => _magToolsMoved?.Invoke(o));
                }
                _magToolsMoved += value;
            }
            remove => _magToolsMoved -= value;
        }
    }
}
