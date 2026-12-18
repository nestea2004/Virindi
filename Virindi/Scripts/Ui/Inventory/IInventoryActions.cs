using AcClient.Core.Session;
using AcClient.Core.World.Inventory;

namespace Virindi.Ui.Inventory;

/// <summary>What the inventory windows ask for. The server answers by updating the model.</summary>
public interface IInventoryActions
{
    void MoveItem(uint item, uint container, int placement);
    void Wield(uint item, EquipMask location);
    void Drop(uint item);
    /// <summary>Hands <paramref name="amount"/> of an item to a person or NPC.</summary>
    void Give(uint item, uint target, int amount);
    void Use(uint item);
    /// <summary>Uses <paramref name="item"/> on <paramref name="target"/> (a mana stone on the player or an item, a kit on a creature).</summary>
    void UseOn(uint item, uint target);
    void SplitStack(uint stack, uint container, int placement, int amount);
    /// <summary>Drops <paramref name="amount"/> off a stack at the player's feet.</summary>
    void SplitToGround(uint stack, int amount);
    void MergeStacks(uint from, uint to, int amount);
    void CloseContainer(uint container);
}

/// <summary>The real thing: every action goes to the server through <see cref="GameClient"/>.</summary>
public sealed class ClientInventoryActions(GameClient client) : IInventoryActions
{
    public void MoveItem(uint item, uint container, int placement) => client.MoveItem(item, container, placement);
    public void Wield(uint item, EquipMask location) => client.Wield(item, location);
    public void Drop(uint item) => client.Drop(item);
    public void Give(uint item, uint target, int amount) => client.Give(target, item, amount);
    public void Use(uint item) => client.Use(item);
    public void UseOn(uint item, uint target) => client.UseWithTarget(item, target);
    public void SplitStack(uint stack, uint container, int placement, int amount) => client.SplitStack(stack, container, placement, amount);
    public void SplitToGround(uint stack, int amount) => client.SplitStackToGround(stack, amount);
    public void MergeStacks(uint from, uint to, int amount) => client.MergeStacks(from, to, amount);
    public void CloseContainer(uint container) => client.CloseContainer(container);
}
