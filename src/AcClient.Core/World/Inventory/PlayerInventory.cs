namespace AcClient.Core.World.Inventory;

/// <summary>
/// What the player carries and wears, and the ground containers (chests, corpses) being looked
/// into. Built from PlayerDescription, CreateObject and ViewContents, then kept current by the
/// server's move, wield, drop and remove messages; <see cref="AcClient.Core.Session.GameClient"/>
/// feeds it on the network thread. Every member is thread-safe: reads return snapshots.
/// </summary>
public sealed class PlayerInventory
{
    /// <summary>Slots of the main pack and of a side pack when the server does not say.</summary>
    public const int DefaultMainPackSlots = 102, DefaultSidePackSlots = 24, DefaultSidePacks = 7;

    private readonly object _lock = new();
    private readonly Dictionary<uint, WorldObject> _objects = new();
    private readonly Dictionary<uint, Contents> _contents = new();
    private readonly Dictionary<uint, EquipMask> _equipped = new();
    private readonly List<uint> _viewing = new();

    /// <summary>A container's two lists: items in its grid and packs in its side slots, in slot order.</summary>
    private sealed class Contents
    {
        public readonly List<uint> Items = new();
        public readonly List<uint> Packs = new();
        public bool Known; // listed by the server, so not just assembled from ContainerIds

        public List<uint> ListFor(ContainerType type) => type == ContainerType.NonContainer ? Items : Packs;
        public bool Remove(uint guid) => Items.Remove(guid) | Packs.Remove(guid);
    }

    /// <summary>Raised after any change, on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>The player's guid: the main pack's container id. 0 until set.</summary>
    public uint PlayerGuid
    {
        get { lock (_lock) return _player; }
        set { lock (_lock) _player = value; }
    }
    private uint _player;

    // ------------------------------------------------------------------ queries

    /// <summary>The object with this guid if the inventory has seen it (carried, worn or in a viewed container).</summary>
    public WorldObject? Get(uint guid)
    {
        lock (_lock) return _objects.GetValueOrDefault(guid);
    }

    /// <summary>The main pack's items in slot order.</summary>
    public IReadOnlyList<WorldObject> MainPack => ItemsOf(PlayerGuid);

    /// <summary>The side packs (and foci) in slot order.</summary>
    public IReadOnlyList<WorldObject> SidePacks
    {
        get { lock (_lock) return Resolve(_contents.GetValueOrDefault(_player)?.Packs); }
    }

    /// <summary>The items in a container's grid (a side pack, the main pack, or a viewed ground container), in slot order.</summary>
    public IReadOnlyList<WorldObject> ItemsOf(uint container)
    {
        lock (_lock) return Resolve(_contents.GetValueOrDefault(container)?.Items);
    }

    /// <summary>Equipped items keyed by the slot(s) each occupies.</summary>
    public IReadOnlyList<(EquipMask Location, WorldObject Item)> Equipped
    {
        get
        {
            lock (_lock)
                return _equipped.Where(e => _objects.ContainsKey(e.Key)).Select(e => (e.Value, _objects[e.Key])).ToList();
        }
    }

    /// <summary>The item occupying <paramref name="slot"/> (any of its bits), if any.</summary>
    public WorldObject? EquippedAt(EquipMask slot)
    {
        lock (_lock)
            foreach (var (guid, location) in _equipped)
                if ((location & slot) != 0 && _objects.TryGetValue(guid, out var item)) return item;
        return null;
    }

    /// <summary>Ground containers (chests, corpses) currently open, oldest first.</summary>
    public IReadOnlyList<WorldObject> OpenContainers
    {
        // Checked on read too: at login the server lists our side packs before it says they are ours.
        get { lock (_lock) return _viewing.Count == 0 ? Array.Empty<WorldObject>() : Resolve(_viewing.Where(g => !IsOwn(g))); }
    }

    /// <summary>The container holding <paramref name="item"/>, or 0 if it is not in a known container.</summary>
    public uint ContainerOf(uint item)
    {
        lock (_lock) return FindContainer(item);
    }

    /// <summary>The slot index of an item in its container's list, or -1.</summary>
    public int PlacementOf(uint item)
    {
        lock (_lock)
        {
            uint container = FindContainer(item);
            if (container == 0) return -1;
            var c = _contents[container];
            int index = c.Items.IndexOf(item);
            return index >= 0 ? index : c.Packs.IndexOf(item);
        }
    }

    /// <summary>Whether the player has the item: in the main pack, a side pack, or worn.</summary>
    public bool IsCarried(uint item)
    {
        lock (_lock)
        {
            if (_equipped.ContainsKey(item)) return true;
            uint container = FindContainer(item);
            return container != 0 && (container == _player || _contents.GetValueOrDefault(_player)?.Packs.Contains(container) == true);
        }
    }

    /// <summary>Everything carried or worn, packs included.</summary>
    public IReadOnlyList<WorldObject> AllCarried()
    {
        lock (_lock)
        {
            var result = new List<WorldObject>();
            if (_contents.TryGetValue(_player, out var main))
            {
                result.AddRange(Resolve(main.Items));
                foreach (uint pack in main.Packs)
                {
                    if (_objects.TryGetValue(pack, out var p)) result.Add(p);
                    if (_contents.TryGetValue(pack, out var inner)) result.AddRange(Resolve(inner.Items));
                }
            }
            result.AddRange(_equipped.Keys.Where(_objects.ContainsKey).Select(g => _objects[g]));
            return result;
        }
    }

    /// <summary>Carried items of a type, e.g. <c>FindCarried(ItemType.Key)</c> for the keys to try on a door.</summary>
    public IReadOnlyList<WorldObject> FindCarried(ItemType type) =>
        AllCarried().Where(o => (o.Type & type) != 0).ToList();

    /// <summary>The total burden of everything carried and worn.</summary>
    public int TotalBurden => AllCarried().Sum(o => o.Details.Burden ?? 0);

    /// <summary>Item slots of a container (its ItemsCapacity, or the usual default).</summary>
    public int CapacityOf(uint container)
    {
        lock (_lock)
        {
            if (_objects.TryGetValue(container, out var c) && c.Details.ItemsCapacity is int n and > 0) return n;
            return container == _player ? DefaultMainPackSlots : DefaultSidePackSlots;
        }
    }

    /// <summary>Empty item slots in a container (its capacity less the items in it; never below zero).</summary>
    public int FreeSlots(uint container) => Math.Max(0, CapacityOf(container) - ItemsOf(container).Count);

    /// <summary>Empty item slots in the main pack and every side pack together (foci hold nothing, so they don't count).</summary>
    public int TotalFreeSlots =>
        FreeSlots(PlayerGuid) + SidePacks.Where(p => p.Type.HasFlag(ItemType.Container)).Sum(p => FreeSlots(p.Guid));

    // ------------------------------------------------------------------ updates (network thread)

    /// <summary>Records an object the server described. Items that name a container or wielder are filed there.</summary>
    public void OnObjectCreated(WorldObject obj)
    {
        bool changed;
        lock (_lock)
        {
            bool known = _objects.ContainsKey(obj.Guid);
            bool relevant = known || obj.Guid == _player || obj.ContainerId != 0 || obj.WielderId != 0
                || _equipped.ContainsKey(obj.Guid) || FindContainer(obj.Guid) != 0 || _viewing.Contains(obj.Guid);
            if (!relevant) return;
            _objects[obj.Guid] = obj;

            // Listed as worn by the character description (or a WieldObject) before it was
            // created: the item's own fields may not say so, so give it the listed slot.
            if (_equipped.TryGetValue(obj.Guid, out var listed) && listed != EquipMask.None
                && obj.ContainerId == 0 && (obj.WielderId == 0 || obj.WielderId == _player))
            {
                obj.WielderId = _player;
                if (obj.Details.CurrentWieldedLocation == EquipMask.None) obj.Details.CurrentWieldedLocation = listed;
            }

            if (obj.WielderId != 0 && obj.WielderId == _player && obj.Details.CurrentWieldedLocation != EquipMask.None)
            {
                Detach(obj.Guid);
                _equipped[obj.Guid] = obj.Details.CurrentWieldedLocation;
            }
            else if (obj.ContainerId != 0 && FindContainer(obj.Guid) != obj.ContainerId)
            {
                // Not listed yet (or listed elsewhere): append it until a listing says where it goes.
                Detach(obj.Guid);
                var type = obj.Type.HasFlag(ItemType.Container) ? ContainerType.Container
                    : (obj.Details.DescriptionFlags & RequiresPackSlot) != 0 ? ContainerType.Foci : ContainerType.NonContainer;
                Ensure(obj.ContainerId).ListFor(type).Add(obj.Guid);
            }
            else if (obj.ContainerId == 0 && obj.WielderId == 0 && obj.Guid != _player && !_viewing.Contains(obj.Guid))
            {
                // Back in the world (dropped, or re-sent as a world object).
                Detach(obj.Guid);
                _objects.Remove(obj.Guid);
            }
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Makes an object known without filing it anywhere (the listing or move that follows does that).</summary>
    public void Track(WorldObject obj)
    {
        lock (_lock) _objects[obj.Guid] = obj;
    }

    private const uint RequiresPackSlot = 0x00800000;

    /// <summary>The PlayerDescription lists: the main pack (items, then side packs) and what is worn.</summary>
    public void Load(InventoryList list)
    {
        lock (_lock)
        {
            var main = Ensure(_player);
            main.Items.Clear();
            main.Packs.Clear();
            main.Known = true;
            foreach (var entry in list.Contents)
            {
                Detach(entry.Guid);
                main.ListFor(entry.Type).Add(entry.Guid);
            }
            _equipped.Clear();
            foreach (var worn in list.Equipped)
            {
                Detach(worn.Guid);
                _equipped[worn.Guid] = worn.Location;
                if (_objects.TryGetValue(worn.Guid, out var o))
                {
                    o.Details.CurrentWieldedLocation = worn.Location;
                    o.Details.Priority = worn.Priority;
                }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>ViewContents: the full listing of a container. A container that is not ours is a ground container now open.</summary>
    public void SetContents(uint container, IReadOnlyList<ContentEntry> entries)
    {
        lock (_lock)
        {
            var c = Ensure(container);
            foreach (uint old in c.Items.Concat(c.Packs).ToList()) Detach(old);
            c.Known = true;
            foreach (var entry in entries)
            {
                Detach(entry.Guid);
                c.ListFor(entry.Type).Add(entry.Guid);
                if (_objects.TryGetValue(entry.Guid, out var o)) o.ContainerId = container;
            }
            if (!IsOwn(container) && !_viewing.Contains(container)) _viewing.Add(container);
        }
        Changed?.Invoke();
    }

    /// <summary>Moves the client has shown before the server confirmed them: where each item was, to put it back if refused.</summary>
    private readonly Dictionary<uint, (uint Container, int Index, bool Pack)> _predicted = new();

    /// <summary>
    /// Shows a move at once, before the server answers (reordering packs and foci feels instant):
    /// the server's InventoryPutObjInContainer then confirms it, and a refusal puts it back.
    /// </summary>
    public void PredictMove(uint item, uint container, int placement, ContainerType type)
    {
        lock (_lock)
        {
            if (!_predicted.ContainsKey(item) && FindContainer(item) is var from and not 0 && _contents.TryGetValue(from, out var c))
            {
                int index = c.Packs.IndexOf(item);
                bool pack = index >= 0;
                if (!pack) index = c.Items.IndexOf(item);
                _predicted[item] = (from, index, pack);
            }
            Detach(item);
            var list = Ensure(container).ListFor(type);
            list.Insert(Math.Clamp(placement, 0, list.Count), item);
        }
        Changed?.Invoke();
    }

    /// <summary>InventoryPutObjInContainer: the item now sits in <paramref name="container"/> at <paramref name="placement"/>.</summary>
    public void PutInContainer(uint item, uint container, int placement, ContainerType type)
    {
        lock (_lock)
        {
            _predicted.Remove(item);
            Detach(item);
            var list = Ensure(container).ListFor(type);
            list.Insert(Math.Clamp(placement, 0, list.Count), item);
            if (_objects.TryGetValue(item, out var o))
            {
                o.ContainerId = container;
                o.WielderId = 0;
                o.Details.CurrentWieldedLocation = EquipMask.None;
                o.Position = null;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>WieldObject: the item is now worn or wielded in <paramref name="location"/>.</summary>
    public void Wield(uint item, EquipMask location)
    {
        lock (_lock)
        {
            Detach(item);
            _equipped[item] = location;
            if (_objects.TryGetValue(item, out var o))
            {
                o.ContainerId = 0;
                o.WielderId = _player;
                o.Details.CurrentWieldedLocation = location;
                o.Position = null;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// The item left the inventory: dropped (InventoryPutObjectIn3D), removed from view
    /// (InventoryRemoveObject) or destroyed (ObjectDelete). Returns whether it was tracked.
    /// </summary>
    public bool Remove(uint item)
    {
        lock (_lock)
        {
            bool had = _objects.Remove(item) | Detach(item);
            if (_contents.Remove(item)) had = true;
            if (_viewing.Remove(item)) had = true;
            if (!had) return false;
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Like <see cref="Remove"/> for an item put back in the world: it stays known (so the
    /// world can draw it) but is no longer in any container or slot.
    /// </summary>
    public void PutIn3D(uint item)
    {
        lock (_lock)
        {
            Detach(item);
            if (_objects.TryGetValue(item, out var o)) { o.ContainerId = 0; o.WielderId = 0; o.Details.CurrentWieldedLocation = EquipMask.None; }
            _objects.Remove(item);
        }
        Changed?.Invoke();
    }

    /// <summary>A ground container was closed (CloseGroundContainer, or we walked away): forget its contents.</summary>
    public void CloseContainer(uint container)
    {
        lock (_lock)
        {
            if (!_viewing.Remove(container)) return;
            if (_contents.Remove(container, out var c))
                foreach (uint guid in c.Items.Concat(c.Packs)) _objects.Remove(guid);
        }
        Changed?.Invoke();
    }

    /// <summary>An object's description changed (its name, its icon): views should redraw if it is one of ours.</summary>
    public void NotifyDescribed(uint guid)
    {
        lock (_lock) if (!_objects.ContainsKey(guid)) return;
        Changed?.Invoke();
    }

    /// <summary>A property update the inventory shows (stack size, value, burden, wield location, ...).</summary>
    public void UpdateInt(uint guid, uint property, int value)
    {
        lock (_lock)
        {
            if (!_objects.TryGetValue(guid, out var o)) return;
            var d = o.Details;
            switch (property)
            {
                case InventoryMessages.PropertyStackSize: d.StackSize = value; break;
                case InventoryMessages.PropertyValue: d.Value = value; break;
                case InventoryMessages.PropertyEncumbrance: d.Burden = value; break;
                case InventoryMessages.PropertyUiEffects: d.UiEffects = (UiEffects)value; break;
                case InventoryMessages.PropertyStructure: d.Structure = (ushort)value; break;
                case InventoryMessages.PropertyCurrentWieldedLocation:
                    d.CurrentWieldedLocation = (EquipMask)value;
                    if (_equipped.ContainsKey(guid) && value != 0) _equipped[guid] = (EquipMask)value;
                    break;
                default: return;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>A ContainerId / WielderId change. Placement follows in the matching event; this files the item meanwhile.</summary>
    public void UpdateInstanceId(uint guid, uint property, uint value)
    {
        lock (_lock)
        {
            if (!_objects.TryGetValue(guid, out var o)) return;
            if (property == InventoryMessages.PropertyContainer)
            {
                o.ContainerId = value;
                if (value != 0 && FindContainer(guid) != value)
                {
                    Detach(guid);
                    var type = o.Type.HasFlag(ItemType.Container) ? ContainerType.Container : ContainerType.NonContainer;
                    Ensure(value).ListFor(type).Add(guid);
                }
            }
            else if (property == InventoryMessages.PropertyWielder)
            {
                o.WielderId = value;
                if (value == 0) _equipped.Remove(guid);
            }
            else return;
        }
        Changed?.Invoke();
    }

    /// <summary>The server refused a move (InventoryServerSaveFailed): nothing moved, but views should redraw.</summary>
    public void NotifyRefused()
    {
        lock (_lock)
        {
            // Undo any move shown ahead of the server.
            foreach (var (item, (container, index, pack)) in _predicted)
            {
                Detach(item);
                var c = Ensure(container);
                var list = pack ? c.Packs : c.Items;
                list.Insert(Math.Clamp(index, 0, list.Count), item);
            }
            _predicted.Clear();
        }
        Changed?.Invoke();
    }

    /// <summary>Forgets everything (logging out).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _objects.Clear();
            _contents.Clear();
            _equipped.Clear();
            _viewing.Clear();
        }
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ helpers (under the lock)

    private Contents Ensure(uint container)
    {
        if (!_contents.TryGetValue(container, out var c)) _contents[container] = c = new Contents();
        return c;
    }

    /// <summary>Takes an item out of whatever list or slot holds it.</summary>
    private bool Detach(uint item)
    {
        bool found = _equipped.Remove(item);
        foreach (var c in _contents.Values) found |= c.Remove(item);
        return found;
    }

    private uint FindContainer(uint item)
    {
        foreach (var (guid, c) in _contents)
            if (c.Items.Contains(item) || c.Packs.Contains(item)) return guid;
        return 0;
    }

    private bool IsOwnPack(uint container) => _contents.GetValueOrDefault(_player)?.Packs.Contains(container) == true;

    /// <summary>Ours: the player, a side pack in the main pack, or anything the player carries.</summary>
    private bool IsOwn(uint container) =>
        container == _player || IsOwnPack(container)
        || (_objects.TryGetValue(container, out var o) && (o.ContainerId == _player || (o.ContainerId != 0 && IsOwnPack(o.ContainerId))));

    private List<WorldObject> Resolve(IEnumerable<uint>? guids) =>
        guids is null ? new() : guids.Where(_objects.ContainsKey).Select(g => _objects[g]).ToList();
}
