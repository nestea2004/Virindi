using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;

namespace AcClient.Core.Automation;

/// <summary>What VTank loot profiles need of the game: the character's level, skills and main pack.</summary>
public partial interface IBotHost
{
    /// <summary>The character, for profile rules on level, skills and free pack slots; null when unknown.</summary>
    IVTankLootCharacter? VTankLootCharacter { get; }
}

public sealed partial class GameClientBotHost
{
    /// <summary>
    /// The skill table (formulas and names, from the portal dat, which the core does not load): set
    /// by the front end. Null: skill levels are unknown, so profile rules on skills don't match.
    /// </summary>
    public Func<uint, SkillInfo?>? LootSkillInfo { get; set; }

    public IVTankLootCharacter? VTankLootCharacter => new ClientLootCharacter(this);

    private sealed class ClientLootCharacter(GameClientBotHost host) : IVTankLootCharacter
    {
        private readonly CharacterWielder _wielder = new(host.Client.Character, host.LootSkillInfo);

        public int Level => _wielder.Level != 0 ? _wielder.Level : host.Client.Sheet.Level;

        public int? Skill(int id, bool buffed) => id <= 0 ? null : _wielder.Skill((uint)id, buffed) is uint v ? (int)v : null;

        public int MainPackFreeSlots => host.Client.Inventory.FreeSlots(host.Client.Inventory.PlayerGuid);
    }
}
