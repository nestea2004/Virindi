using AcClient.Core.World.Character;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Automation
{
    /// <summary>What the meta expression functions need beyond the other modules' host members.</summary>
    public partial interface IBotHost
    {
        /// <summary>The character's attributes, vitals and skills as the server sent them.</summary>
        CharacterStats ExprCharacter { get; }
        /// <summary>The skill table from the dats (for base skill values), or null when not loaded.</summary>
        IReadOnlyDictionary<uint, SkillInfo>? ExprSkills { get; }
        /// <summary>The selected object (the UI's target), or null.</summary>
        uint? ExprSelected { get; }
        /// <summary>Selects an object. False when the selection can't be changed from here.</summary>
        bool ExprSelect(uint guid);
        /// <summary>The container (corpse, chest) the player has open, or null.</summary>
        uint? ExprOpenContainer { get; }
        /// <summary>The quest log (from @myquests), or null when the UI keeps none.</summary>
        QuestLog? ExprQuests { get; }
        string ExprWorldName { get; }
        /// <summary>Server time in seconds; NaN when not connected.</summary>
        double ExprServerTime { get; }
        /// <summary>Runs a typed /command (chatbox[\/vt ...]). False when nothing handled it.</summary>
        bool ExprCommand(string text);
    }

    public sealed partial class GameClientBotHost
    {
        /// <summary>Set by the UI once the dats are read.</summary>
        public IReadOnlyDictionary<uint, SkillInfo>? ExprSkills { get; set; }

        /// <summary>The UI's selection: set by the UI as it changes.</summary>
        public Func<uint?>? ExprSelection { get; set; }

        /// <summary>Changes the UI's selection.</summary>
        public Action<uint>? ExprSelector { get; set; }

        /// <summary>The UI's quest log.</summary>
        public QuestLog? ExprQuests { get; set; }

        /// <summary>Handles typed commands (the UI's chat command handler). Returns true if it took the line.</summary>
        public Func<string, bool>? ExprCommandHandler { get; set; }

        public CharacterStats ExprCharacter => Client.Character;
        public uint? ExprSelected => ExprSelection?.Invoke();

        public bool ExprSelect(uint guid)
        {
            if (ExprSelector is not { } select) return false;
            Post(() => select(guid));
            return true;
        }

        public uint? ExprOpenContainer
        {
            get
            {
                try { return Client.Inventory.OpenContainers.LastOrDefault()?.Guid; }
                catch (InvalidOperationException) { return null; } // changed on the network thread mid-read
            }
        }

        public string ExprWorldName => Client.Server?.Name ?? "";
        public double ExprServerTime => Client.ServerTime;
        public bool ExprCommand(string text) => ExprCommandHandler?.Invoke(text) ?? false;
    }
}
