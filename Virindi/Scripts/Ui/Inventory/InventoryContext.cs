using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// What the inventory windows share: the model, the icons, the action sink, and the rules for
/// what a drop or a double-click means (move, split, merge, wield, unwield, drop, use, open).
/// </summary>
public sealed class InventoryContext(PlayerInventory model, IInventoryActions actions, ItemIcons? icons)
{
    public PlayerInventory Model { get; } = model;
    public IInventoryActions Actions { get; } = actions;
    public ItemIcons? Icons { get; } = icons;

    /// <summary>All the packs as one bag, in the order the player arranged.</summary>
    public OneBag Bag { get; } = new(model);

    /// <summary>A side pack (or the main pack, as the player's guid) should be shown.</summary>
    public event Action<uint>? OpenPackRequested;
    /// <summary>The Ust was used: opens the salvage window.</summary>
    public Action<WorldObject>? SalvageRequested { get; set; }
    /// <summary>A line for the chat window that only you see (what salvaging gave).</summary>
    public Action<string>? Say { get; set; }
    /// <summary>A slot was clicked once.</summary>
    public event Action<ItemSlot>? SlotClicked;

    // ------------------------------------------------------------------ tooltips

    /// <summary>The cached appraisal of an object, if any (the client's <c>Appraisals</c>); null: tooltips use the basics only.</summary>
    public Func<uint, ItemAppraisal?>? Appraisal { get; set; }

    /// <summary>Asks the server to appraise an object (quietly: nothing pops up, nothing goes to chat).</summary>
    public Action<uint>? RequestAppraisal { get; set; }

    /// <summary>Spell names by id, for the spells on a tooltip.</summary>
    public Func<uint, string?>? SpellName { get; set; }

    /// <summary>The character's numbers, so requirements it doesn't meet show in red; null: unknown.</summary>
    public IWielderStats? Wielder { get; set; }

    /// <summary>The character's carrying capacity in burden units (0: unknown), for the burden meter.</summary>
    public Func<int>? BurdenCapacity { get; set; }

    /// <summary>How many side-pack slots the character has (packs and foci together); null: the usual 7.</summary>
    public Func<int?>? SidePackSlots { get; set; }

    /// <summary>The side-pack slot count to show: what the server says, at least as many as are filled.</summary>
    public int SideSlotCount => Math.Clamp(Math.Max(SidePackSlots?.Invoke() ?? PlayerInventory.DefaultSidePacks, Model.SidePacks.Count), 1, 16);

    /// <summary>The slot under the mouse, or null; raised on enter and leave.</summary>
    public event Action<ItemSlot?>? HoverChanged;

    /// <summary>The slot under the mouse, or null.</summary>
    public ItemSlot? Hovered { get; private set; }

    private readonly Dictionary<uint, ulong> _asked = new();

    public void Hover(ItemSlot slot)
    {
        Hovered = slot;
        HoverChanged?.Invoke(slot);
    }

    public void Unhover(ItemSlot slot)
    {
        if (Hovered != slot) return;
        Hovered = null;
        HoverChanged?.Invoke(null);
    }

    /// <summary>
    /// The appraisal for a tooltip: the cached one at once, and a quiet request to the server
    /// when there is none (at most every 3 s per item) or it is getting old (every 30 s;
    /// sooner for a worn thing that earns XP).
    /// </summary>
    public ItemAppraisal? AppraisalFor(uint guid)
    {
        var known = Appraisal?.Invoke(guid);
        if (RequestAppraisal is { } ask)
        {
            ulong now = Time.GetTicksMsec();
            ulong wait = known is null ? 3_000ul : ItemLevel.Of(known) is { IsMax: false } && !Bag.Holds(guid) ? 5_000ul : 30_000ul;
            if (!_asked.TryGetValue(guid, out ulong last) || now - last >= wait)
            {
                _asked[guid] = now;
                try { ask(guid); } catch (Exception) { /* not connected: the basics will do */ }
            }
        }
        return known;
    }

    /// <summary>The tooltip of an item, from whatever is known about it now.</summary>
    public ItemTooltip TooltipFor(WorldObject item) =>
        ItemTooltips.Build(item, AppraisalFor(item.Guid), SpellName ?? (_ => null), Wielder);

    private const EquipMask Weapons = EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.TwoHanded | EquipMask.Held;
    private const EquipMask EitherSide = EquipMask.WristWearLeft | EquipMask.WristWearRight | EquipMask.FingerWearLeft | EquipMask.FingerWearRight;

    /// <summary>
    /// The one worn item <paramref name="item"/> would replace, for a "currently equipped" comparison: none when the
    /// item is itself worn, can't be worn, or would go on a free side (a ring or bracelet with a hand or wrist
    /// empty). Armor that covers several places compares with the worn piece that shares the most of them
    /// (a coat with the breastplate, not the pauldrons).
    /// </summary>
    public List<WorldObject> EquippedInstead(WorldObject item)
    {
        var valid = item.Details.ValidLocations;
        if (valid == EquipMask.None || item.WielderId != 0 || item.Details.CurrentWieldedLocation != EquipMask.None) return [];
        // Weapons compare against whatever weapon is in hand, whichever kind it is.
        if ((valid & Weapons) != 0) valid |= Weapons;
        // A ring or bracelet takes a free side first: then it replaces nothing.
        if ((valid & EitherSide) != 0 && EquipSlots.Split(valid & EitherSide).Any(slot => Model.EquippedAt(slot) is null)) return [];
        WorldObject? best = null;
        int bestShared = 0;
        foreach (var slot in EquipSlots.Split(valid))
        {
            if (Model.EquippedAt(slot) is not { } worn || worn.Guid == item.Guid) continue;
            // Where it is worn, as far as it overlaps; at least the slot it was found in.
            int shared = Math.Max(1, System.Numerics.BitOperations.PopCount((uint)(worn.Details.CurrentWieldedLocation & valid)));
            if (shared > bestShared) (best, bestShared) = (worn, shared);
        }
        return best is null ? [] : [best];
    }

    // ------------------------------------------------------------------ drag payload

    public static Variant DragData(uint guid, bool split) =>
        new Godot.Collections.Dictionary { ["virindi_item"] = guid, ["split"] = split };

    public static (uint Guid, bool Split)? ReadDrag(Variant data)
    {
        if (data.VariantType != Variant.Type.Dictionary) return null;
        var d = data.AsGodotDictionary();
        if (!d.ContainsKey("virindi_item")) return null;
        return (d["virindi_item"].AsUInt32(), d.ContainsKey("split") && d["split"].AsBool());
    }

    // ------------------------------------------------------------------ rules

    public bool CanDrop(uint guid, DropTarget target, WorldObject? occupant)
    {
        var item = Model.Get(guid);
        if (item is null || occupant?.Guid == guid || guid == Model.PlayerGuid) return false; // the main pack (you) only goes on the quick bar
        if (target.World) return Model.IsCarried(guid);
        // A mana stone (or kit) on an equipment slot or the character: use it on yourself.
        if (target.Slot != EquipMask.None && UsesOnSelf(item)) return Model.IsCarried(guid);
        if (target.Slot != EquipMask.None) return ChooseLocation(item, target.Slot) != EquipMask.None;
        // A pack or focus dropped on a side-pack slot (empty or not) moves to that slot.
        if (target.SideSlot >= 0 && IsSideItem(item)) return Model.IsCarried(guid);
        if (target.OneBag) return !IsSideItem(item) || !Model.IsCarried(guid); // packs have their own row
        if (target.Container == 0 || target.Container == guid) return false;
        // Packs only go in the main pack's side slots, never inside another pack.
        bool isPack = item.Type.HasFlag(ItemType.Container);
        if (target.PackSlot && !IsSideItem(item)) return false;
        if (Model.Get(target.Container) is { } into && into.Guid != Model.PlayerGuid && !into.Type.HasFlag(ItemType.Container)) return false; // into a focus
        return !isPack || target.Container == Model.PlayerGuid;
    }

    /// <summary>Packs and foci: the things that live in the side-pack slots.</summary>
    public static bool IsSideItem(WorldObject item) =>
        item.Type.HasFlag(ItemType.Container) || (item.Details.DescriptionFlags & 0x00800000) != 0; // RequiresPackSlot

    /// <summary>The person or creature under the mouse in the 3D view (set by the world screen), for handing items over.</summary>
    public Func<WorldObject?>? WorldTarget { get; set; }

    /// <summary>
    /// Dropped on someone in the 3D view: hand it to them (NPCs take quest items, even attuned
    /// ones, this way; the ground refuses those). A split drag hands over half the stack.
    /// </summary>
    public bool TryGive(uint guid, bool split)
    {
        if (Model.Get(guid) is not { } item || WorldTarget?.Invoke() is not { } person) return false;
        if (!(person.IsCreature || person.IsPlayer) || person.Guid == Model.PlayerGuid) return false;
        uint to = person.Guid;
        WithAmount(item, split, n => Actions.Give(guid, to, n));
        return true;
    }

    /// <summary>
    /// Asks how many to take off a stack (a Shift-drag; see <see cref="SplitAmountPopup"/>) and
    /// answers with the amount, or not at all when the player cancels. Unset: half.
    /// </summary>
    public Action<WorldObject, Action<int>>? AskAmount { get; set; }

    /// <summary>Items offered away (in the vendor's sell list): their slots are outlined.</summary>
    public Func<uint, bool>? Offered { get; set; }

    /// <summary>The carried items at their maximum level: a star on their icons.</summary>
    public MaxedItems Maxed { get; } = new();

    /// <summary>Notes which items are maxed and asks about one not looked at yet (called about twice a second).</summary>
    public void WatchLevels()
    {
        if (Appraisal is null) return;
        if (Maxed.Update(Model.AllCarried(), Appraisal, Time.GetTicksMsec() / 1000.0, out uint ask)) RaiseOfferedChanged(); // redraws the slots
        if (ask == 0) return;
        try { RequestAppraisal?.Invoke(ask); } catch (Exception) { /* not connected: asked again later */ }
    }

    /// <summary>Raised when what <see cref="Offered"/> says may have changed.</summary>
    public event Action? OfferedChanged;

    public void RaiseOfferedChanged() => OfferedChanged?.Invoke();

    /// <summary>Runs <paramref name="then"/> with the whole stack, or with the amount the player picks when splitting.</summary>
    private void WithAmount(WorldObject item, bool split, Action<int> then)
    {
        int stack = item.Details.StackSize ?? 1;
        if (!split && item.Guid == Picked && SplitAmount is { } chosen && chosen < stack)
        {
            SplitAmount = null; // for one drag; the slider goes back to the whole stack
            then(chosen);
            return;
        }
        if (!split || stack < 2) { then(stack); return; }
        uint guid = item.Guid;
        void Chosen(int n)
        {
            // The stack may have changed while the player chose.
            int now = Model.Get(guid)?.Details.StackSize ?? 0;
            if (now > 0) then(StackSplit.Clamp(n, now));
        }
        if (AskAmount is { } ask) ask(item, Chosen);
        else Chosen(StackSplit.Default(stack));
    }

    public void Drop(uint guid, bool split, DropTarget target, WorldObject? occupant)
    {
        var item = Model.Get(guid);
        if (item is null || !CanDrop(guid, target, occupant)) return;
        int stack = item.Details.StackSize ?? 1;

        // Dropped on the 3D view: a mana stone charges what you wear instead of landing on the ground.
        if (target.World && item.Type.HasFlag(ItemType.ManaStone)) { UseOnSelf(item); return; }
        if (target.World)
        {
            WithAmount(item, split, n =>
            {
                if (n >= (Model.Get(guid)?.Details.StackSize ?? 1)) Actions.Drop(guid);
                else Actions.SplitToGround(guid, n);
            });
            return;
        }
        if (target.Slot != EquipMask.None && UsesOnSelf(item)) { UseOnSelf(item); return; }
        if (target.SideSlot >= 0 && IsSideItem(item))
        {
            int slot = Math.Min(target.SideSlot, Math.Max(0, Model.SidePacks.Count - (Model.SidePacks.Any(p => p.Guid == guid) ? 1 : 0)));
            // Show it in the new slot now; the server's answer confirms it (or a refusal puts it back).
            var type = item.Type.HasFlag(ItemType.Container) ? ContainerType.Container : ContainerType.Foci;
            Model.PredictMove(guid, Model.PlayerGuid, slot, type);
            Actions.MoveItem(guid, Model.PlayerGuid, slot);
            return;
        }
        if (target.Slot != EquipMask.None) { WieldClearing(item, ChooseLocation(item, target.Slot)); return; }

        if (target.OneBag) WithAmount(item, split, n => PutInBag(guid, n, occupant));
        else WithAmount(item, split, n => MoveAmount(guid, n, target, occupant));
    }

    /// <summary>Moves <paramref name="amount"/> of a stack: onto a matching stack where there is room, else to the slot (split off, or all of it).</summary>
    private void MoveAmount(uint guid, int amount, DropTarget target, WorldObject? occupant)
    {
        if (Model.Get(guid) is not { } item) return;
        int stack = item.Details.StackSize ?? 1;
        if (Merge(item, amount, occupant)) return;
        if (amount < stack) Actions.SplitStack(guid, target.Container, target.Placement, amount);
        else Actions.MoveItem(guid, target.Container, target.Placement);
    }

    /// <summary>Adds to the stack dropped on, when it is the same thing and has room.</summary>
    private bool Merge(WorldObject item, int amount, WorldObject? occupant)
    {
        if (occupant is not { } other || other.Guid == item.Guid || other.WeenieClassId != item.WeenieClassId
            || !other.Details.IsStackable || !item.Details.IsStackable) return false;
        int room = (other.Details.MaxStackSize ?? 0) - (other.Details.StackSize ?? 1);
        if (room <= 0) return false;
        Actions.MergeStacks(item.Guid, other.Guid, Math.Min(amount, room));
        return true;
    }

    /// <summary>
    /// Dropped in the one bag: onto a matching stack; something already in a pack only changes
    /// place on screen; part of a stack, worn things and loot go in a pack with room.
    /// </summary>
    private void PutInBag(uint guid, int amount, WorldObject? occupant)
    {
        if (Model.Get(guid) is not { } item || Merge(item, amount, occupant)) return;
        if (IsSideItem(item)) { Actions.MoveItem(guid, Model.PlayerGuid, 0); return; }
        bool inPacks = Bag.Holds(guid);
        if (amount < (item.Details.StackSize ?? 1))
        {
            uint into = Bag.PackWithRoom(inPacks ? Model.ContainerOf(guid) : 0);
            Actions.SplitStack(guid, into, Model.ItemsOf(into).Count, amount);
            return;
        }
        Bag.Place(guid, occupant?.Guid ?? 0);
        if (inPacks) { BagArranged?.Invoke(); return; }
        uint pack = Bag.PackWithRoom();
        Actions.MoveItem(guid, pack, Model.ItemsOf(pack).Count);
    }

    /// <summary>The one bag's order was changed by a drag.</summary>
    public event Action? BagArranged;

    /// <summary>The Stack button put a whole stack into another: (the one gone, the one it is in now).</summary>
    public event Action<uint, uint>? StackJoined;
    public void RaiseStackJoined(uint gone, uint into) => StackJoined?.Invoke(gone, into);

    /// <summary>Double-click: unwield what is worn, open packs, take from ground containers, wield wieldables, use the rest.</summary>
    public void Activate(WorldObject item, ItemSlot slot)
    {
        if (Model.EquippedAt(item.Details.CurrentWieldedLocation) is { } worn && worn.Guid == item.Guid && item.Details.CurrentWieldedLocation != EquipMask.None)
            Actions.MoveItem(item.Guid, Model.PlayerGuid, 0);
        else if (item.Type.HasFlag(ItemType.Container) && Model.IsCarried(item.Guid))
            OpenPackRequested?.Invoke(item.Guid);
        else if (!Model.IsCarried(item.Guid))
            Actions.MoveItem(item.Guid, Model.PlayerGuid, 0); // loot from a chest or corpse
        else if (item.Details.CanWield)
            WieldClearing(item, ChooseLocation(item, EquipMask.None));
        else if (Salvaging.IsUst(item) && SalvageRequested is { } salvage)
            salvage(item);
        else if (NeedsTarget(item))
            Arm(item);
        else
            Actions.Use(item.Guid);
    }

    // ---------------------------------------------------------------- use on a target

    /// <summary>Things used on something else (kits, mana stones, keys, salvage): a click picks them up to choose a target.</summary>
    public static bool NeedsTarget(WorldObject item) => AcClient.Core.World.Inventory.UseRules.NeedsTarget(item);

    /// <summary>The item picked up to be used on a target (AC's targeting mode); null when none.</summary>
    public WorldObject? Armed { get; private set; }

    /// <summary>Raised when <see cref="Armed"/> changes.</summary>
    public event Action<WorldObject?>? ArmedChanged;

    /// <summary>A short line for the player (shown as a notice).</summary>
    public Action<string>? Notice { get; set; }

    /// <summary>Picks <paramref name="item"/> up to use on a target; the same item again puts it down.</summary>
    public void Arm(WorldObject item)
    {
        if (Armed?.Guid == item.Guid) { Disarm(); return; }
        Armed = item;
        ArmedChanged?.Invoke(item);
        string self = UsesOnSelf(item) ? "your main-pack shortcut or bag for yourself, " : "";
        Notice?.Invoke($"Use {item.Name} on what? Choose {self}something in the world, or an item. Esc cancels.");
    }

    public void Disarm()
    {
        if (Armed is null) return;
        Armed = null;
        ArmedChanged?.Invoke(null);
    }

    /// <summary>Uses the picked-up item on <paramref name="target"/>; false if nothing is picked up.</summary>
    public bool UseArmedOn(uint target)
    {
        if (Armed is not { } item) return false;
        Disarm();
        if (target == item.Guid) return true;
        Actions.UseOn(item.Guid, target);
        return true;
    }

    /// <summary>The player as a target: the picked-up item on yourself, else false.</summary>
    public bool UseArmedOnSelf() => Model.PlayerGuid != 0 && UseArmedOn(Model.PlayerGuid);

    /// <summary>Shift + right-click: wears or wields an item in your packs, as a double-click does; false when it can't be.</summary>
    public bool EquipFromPack(WorldObject item)
    {
        if (!AcClient.Core.World.Inventory.UseRules.EquipsFromPack(item, Model.IsCarried(item.Guid), Offered?.Invoke(item.Guid) == true)) return false;
        WieldClearing(item, ChooseLocation(item, EquipMask.None));
        return true;
    }

    /// <summary>A right-click on an item: true when something else took it (the vendor's sell box), so it isn't inspected.</summary>
    public Func<WorldObject, bool>? RightClick { get; set; }

    /// <summary>
    /// Things used on a target that the player can be: mana stones (on yourself they charge every
    /// equipped item that needs mana) and kits aimed at creatures (healing kits). A plain use of
    /// these fails on the server ("ActOnUse undefined"), so a click uses them on the player.
    /// </summary>
    public static bool UsesOnSelf(WorldObject item) => AcClient.Core.World.Inventory.UseRules.UsesOnSelf(item);

    /// <summary>Uses a mana stone or kit on the player.</summary>
    public void UseOnSelf(WorldObject item)
    {
        if (Model.PlayerGuid != 0) Actions.UseOn(item.Guid, Model.PlayerGuid);
    }

    /// <summary>The character model in the equipment view takes mana stones and kits (used on you) and wieldables (worn).</summary>
    public bool CanDropOnCharacter(uint guid) =>
        Model.Get(guid) is { } item && Model.IsCarried(guid) && (UsesOnSelf(item) || item.Details.CanWield);

    public void DropOnCharacter(uint guid)
    {
        if (Model.Get(guid) is not { } item || !CanDropOnCharacter(guid)) return;
        if (UsesOnSelf(item)) UseOnSelf(item);
        else WieldClearing(item, ChooseLocation(item, EquipMask.None));
    }

    /// <summary>
    /// Wields <paramref name="item"/>, first putting what is in the way back in the main pack
    /// (a sword when an orb goes in hand): the server refuses a wield into an occupied slot.
    /// </summary>
    public void WieldClearing(WorldObject item, EquipMask location)
    {
        if (location == EquipMask.None) return;
        foreach (var other in WieldConflicts.For(item.Guid, location, Model.Equipped))
            Actions.MoveItem(other.Guid, Model.PlayerGuid, 0);
        Actions.Wield(item.Guid, location);
    }

    public void Clicked(ItemSlot slot)
    {
        if (slot.Item is { } item) Pick(item.Guid);
        SlotClicked?.Invoke(slot);
    }

    /// <summary>The item last clicked in a pack or on the paperdoll: what plugins are told is selected. 0: none.</summary>
    public uint Picked { get; private set; }

    /// <summary>How many of the selected stack the next drag takes (the selected item frame's slider); null: all of it.</summary>
    public int? SplitAmount { get; set; }

    /// <summary>Marks an item as the selected one (0: none). Your combat target is left alone.</summary>
    public void Pick(uint item)
    {
        if (Picked == item) return;
        Picked = item;
        SplitAmount = null;
        RaiseOfferedChanged(); // redraws the slots
    }

    /// <summary>An item was right-clicked: appraise it (true: summary in chat and the inspect window; false, with Shift: the chat line only).</summary>
    public event Action<uint, bool>? InspectRequested;

    public void Inspect(WorldObject item, bool window) => InspectRequested?.Invoke(item.Guid, window);

    /// <summary>
    /// The location to send with a wield. Armour and clothing send every slot they cover; rings
    /// and bracelets pick one side (the slot dropped on, else a free one).
    /// </summary>
    public EquipMask ChooseLocation(WorldObject item, EquipMask slot)
    {
        var valid = item.Details.ValidLocations;
        if (valid == EquipMask.None) return EquipMask.None;
        if (slot != EquipMask.None && (valid & slot) == 0) return EquipMask.None;

        foreach (var pair in new[] { EquipMask.FingerWearLeft | EquipMask.FingerWearRight, EquipMask.WristWearLeft | EquipMask.WristWearRight })
        {
            if ((valid & pair) == 0 || (valid & ~pair) != 0) continue;
            if (slot != EquipMask.None) return slot & valid;
            foreach (var side in EquipSlots.Split(valid & pair))
                if (Model.EquippedAt(side) is null) return side;
            return EquipSlots.Split(valid & pair).First();
        }
        // Weapons and other one-of-several slots (MeleeWeapon | Held, say): the slot dropped on.
        if (slot != EquipMask.None && (valid & (EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.Held | EquipMask.TwoHanded | EquipMask.Shield)) != 0)
            return slot & valid;
        return valid;
    }
}
