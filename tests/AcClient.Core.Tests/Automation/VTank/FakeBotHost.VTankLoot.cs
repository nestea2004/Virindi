using AcClient.Core.Automation.VTank.Loot;

namespace AcClient.Core.Tests.Automation;

/// <summary>The VTank loot member of the fake game: a character with set level, skills and free main pack slots.</summary>
public sealed partial class FakeBotHost
{
    public FakeLootCharacter LootCharacter { get; } = new();

    public IVTankLootCharacter? VTankLootCharacter => LootCharacter;

    public sealed class FakeLootCharacter : IVTankLootCharacter
    {
        public int Level { get; set; } = 100;
        public int MainPackFreeSlots { get; set; } = 50;
        public Dictionary<int, int> Buffed { get; } = new();
        public Dictionary<int, int> Base { get; } = new();

        public int? Skill(int id, bool buffed) => (buffed ? Buffed : Base).TryGetValue(id, out int v) ? v : null;
    }
}
