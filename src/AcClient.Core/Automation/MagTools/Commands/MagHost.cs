using AcClient.Core.Messages;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation
{
    /// <summary>What the Mag-Tools chat commands need of the game beyond the macro's own members.</summary>
    public partial interface IBotHost
    {
        /// <summary>The object selected in the world (the HUD's target), or null.</summary>
        uint? MagSelected { get; }
        /// <summary>Selects <paramref name="guid"/> as the world target; false when the client can't.</summary>
        bool MagSelect(uint guid);
        void MagDrop(uint item);
        void MagFellowCreate(string name);
        void MagFellowOpen(bool open);
        void MagFellowQuit(bool disband);
        /// <summary>The vendor whose shop is open, or null.</summary>
        VendorInfo? MagVendor { get; }
        void MagVendorBuy(IReadOnlyList<(uint Amount, uint Item)> items);
        void MagVendorSell(IReadOnlyList<(uint Amount, uint Item)> items);
        /// <summary>The containers the player has open (corpses, chests, packs on the ground).</summary>
        IReadOnlyList<uint> MagOpenContainers { get; }
        /// <summary>Closes the game; false when the client gives no way to.</summary>
        bool MagQuit();
        /// <summary>The mouse position in the game window, or null when unknown.</summary>
        (int X, int Y)? MagCursor { get; }
        /// <summary>Answers the confirmation dialog on screen ("yes", "no", "ok"); false when there is none or the client has no dialogs.</summary>
        bool MagClick(string answer);
        /// <summary>Where "/mt dumpspells" writes its file.</summary>
        string MagDumpFolder { get; }
    }

    public sealed partial class GameClientBotHost
    {
        /// <summary>The UI's target, set by the world screen.</summary>
        public Func<uint?>? MagSelectedProvider { get; set; }
        /// <summary>Selects an object in the UI (ring, target frame), set by the world screen.</summary>
        public Func<uint, bool>? MagSelectHandler { get; set; }
        /// <summary>Closes the game, set by the UI.</summary>
        public Action? MagQuitHandler { get; set; }
        /// <summary>The mouse in the game window, set by the UI.</summary>
        public Func<(int X, int Y)?>? MagCursorProvider { get; set; }
        /// <summary>Answers a confirmation dialog, set by the UI if it shows them.</summary>
        public Func<string, bool>? MagClickHandler { get; set; }

        public uint? MagSelected => MagSelectedProvider?.Invoke();
        public bool MagSelect(uint guid) => MagSelectHandler?.Invoke(guid) ?? false;
        public void MagDrop(uint item) => Client.Drop(item);
        public void MagFellowCreate(string name) => Client.SendAction(s => ChatMessages.FellowshipCreate(s, name));
        public void MagFellowOpen(bool open) => Client.SendAction(s => ChatMessages.FellowshipChangeOpenness(s, open));
        public void MagFellowQuit(bool disband) => Client.SendAction(s => ChatMessages.FellowshipQuit(s, disband));
        public VendorInfo? MagVendor => Client.Vendor;
        public void MagVendorBuy(IReadOnlyList<(uint Amount, uint Item)> items) { if (Client.Vendor is { } v) Client.VendorBuy(v.Guid, items, v.CurrencyWcid); }
        public void MagVendorSell(IReadOnlyList<(uint Amount, uint Item)> items) { if (Client.Vendor is { } v) Client.VendorSell(v.Guid, items); }
        public IReadOnlyList<uint> MagOpenContainers
        {
            get
            {
                var containers = Client.Inventory.OpenContainers;
                if (containers.Count == 0) return Array.Empty<uint>();
                var ids = new uint[containers.Count];
                for (int i = 0; i < ids.Length; i++) ids[i] = containers[i].Guid;
                return ids;
            }
        }
        public bool MagQuit()
        {
            if (MagQuitHandler is not { } quit) return false;
            quit();
            return true;
        }
        public (int X, int Y)? MagCursor => MagCursorProvider?.Invoke();
        public bool MagClick(string answer) => MagClickHandler?.Invoke(answer) ?? false;
        public string MagDumpFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Virindi");
    }
}
