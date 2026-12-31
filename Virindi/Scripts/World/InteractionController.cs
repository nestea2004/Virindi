using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.World;

/// <summary>
/// Using things: R or a double-click uses the target (doors, NPCs, chests, portals, lifestones,
/// levers), "/usekey" uses a carried key or lockpick on it, and server state changes (doors
/// opening and turning ethereal, locks) reach the markers and the target frame's hint.
/// Client events arrive on the network thread and are posted to the main thread.
/// </summary>
public partial class InteractionController : Node
{
    private readonly GameClient _client;
    private readonly Main _main;
    private readonly Hud _hud;
    private readonly IReadOnlyDictionary<uint, ObjectMarker> _markers;
    private WorldObject? _target;

    /// <summary>Joins the chess game at a game board.</summary>
    public Action<uint>? JoinChess { get; set; }

    public InteractionController(GameClient client, Main main, Hud hud, IReadOnlyDictionary<uint, ObjectMarker> markers)
    {
        _client = client;
        _main = main;
        _hud = hud;
        _markers = markers;
        Name = "Interaction";
    }

    public override void _Ready()
    {
        _client.ObjectStateChanged += OnStateChanged;
        _client.ObjectMotionChanged += OnMotionChanged;
        _hud.ChatCommand = OnChatCommand;
    }

    public override void _ExitTree()
    {
        _client.ObjectStateChanged -= OnStateChanged;
        _client.ObjectMotionChanged -= OnMotionChanged;
        if (_hud.ChatCommand == OnChatCommand) _hud.ChatCommand = null;
    }

    /// <summary>The object now targeted (or none); refreshes the target frame's hint.</summary>
    public void Select(WorldObject? target)
    {
        _target = target;
        RefreshHint();
    }

    /// <summary>Uses the current target, if any. Returns false when there is nothing to use.</summary>
    public bool UseTarget() => _target is not null && Use(_target);

    /// <summary>Asks the server to use <paramref name="obj"/>. Out of reach is fine: the server walks the player there first.</summary>
    public bool Use(WorldObject obj)
    {
        if (Interactions.UsePicksUp(obj)) return PickUp(obj);
        if ((obj.Type & ItemType.Gameboard) != 0 && JoinChess is { } join)
        {
            join(obj.Guid);
            return true;
        }
        if (!Interactions.CanUse(obj))
        {
            Say(obj.IsPlayer ? "" : $"You can't use the {obj.Name}.");
            return false;
        }
        _client.Use(obj.Guid);
        return true;
    }

    /// <summary>The pick-up key: takes the item selected in an open corpse or chest, else the target on the ground.</summary>
    /// <param name="picked">The item last selected in a window, or 0.</param>
    public void PickUpSelected(uint picked)
    {
        var item = picked != 0 && _client.Objects.TryGetValue(picked, out var o) ? o : _target;
        if (item is null) { Say("Select something to pick up first."); return; }
        if (_client.Inventory.IsCarried(item.Guid)) { Say($"You already have the {item.Name}."); return; }
        PickUp(item);
    }

    /// <summary>Asks the server to put <paramref name="obj"/> in the main pack; it walks the player there first.</summary>
    private bool PickUp(WorldObject obj)
    {
        if (_client.PlayerGuid is not { } self) return false;
        if (obj.IsInWorld && !Interactions.CanPickUp(obj))
        {
            Say(obj.IsPlayer ? "" : $"You can't pick up the {obj.Name}.");
            return false;
        }
        _client.MoveItem(obj.Guid, self, 0);
        return true;
    }

    /// <summary>Uses a carried key (or else a lockpick) on <paramref name="target"/>.</summary>
    public void UseUnlocker(WorldObject target)
    {
        if (_client.PlayerGuid is not { } self) return;
        if (Interactions.FindUnlocker(_client.Objects.Values.ToList(), self) is not { } unlocker)
        {
            Say("You have no key or lockpick.");
            return;
        }
        Say($"Using your {unlocker.Name} on the {target.Name}.");
        _client.UseWithTarget(unlocker.Guid, target.Guid);
    }

    // ------------------------------------------------------------------ events (network thread)

    private void OnStateChanged(WorldObject obj) => _main.Post(this, () =>
    {
        if (_markers.TryGetValue(obj.Guid, out var marker)) marker.SetPhysicsState(obj.PhysicsState);
        if (obj.Guid == _target?.Guid) RefreshHint();
    });

    private void OnMotionChanged(uint guid, MotionState state) => _main.Post(this, () =>
    {
        if (guid == _target?.Guid) RefreshHint();
    });

    // ------------------------------------------------------------------ chat commands

    /// <summary>
    /// "/use" uses the target, "/use name" the nearest object of that name, "/usekey" (or
    /// "/unlock") a key or lockpick on the target, "/use item on name" a carried item on an object.
    /// </summary>
    private bool OnChatCommand(string line)
    {
        string[] words = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string command = words[0].ToLowerInvariant();
        string rest = words.Length > 1 ? words[1] : "";

        switch (command)
        {
            case "/usekey" or "/unlock":
            {
                var target = rest == "" ? _target : Nearest(rest);
                if (target is null) Say("Select a door or chest first (or /usekey name).");
                else UseUnlocker(target);
                return true;
            }
            case "/use":
            {
                int on = rest.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
                if (on >= 0) return UseItemOn(rest[..on].Trim(), rest[(on + 4)..].Trim());
                var target = rest == "" ? _target : Nearest(rest);
                if (target is null) Say(rest == "" ? "Select something to use first." : $"There is no {rest} nearby.");
                else Use(target);
                return true;
            }
            default:
                return false;
        }
    }

    private bool UseItemOn(string itemName, string targetName)
    {
        var item = _client.PlayerGuid is { } self
            ? _client.Objects.Values.ToList().FirstOrDefault(o => !o.IsInWorld && Carried(o, self) && o.Name.Contains(itemName, StringComparison.OrdinalIgnoreCase))
            : null;
        var target = targetName is "" or "target" ? _target : Nearest(targetName);
        if (item is null) Say($"You aren't carrying a {itemName}.");
        else if (target is null) Say($"There is no {targetName} nearby.");
        else _client.UseWithTarget(item.Guid, target.Guid);
        return true;
    }

    private bool Carried(WorldObject o, uint self) =>
        o.ContainerId == self || o.WielderId == self
        || (_client.Objects.TryGetValue(o.ContainerId, out var pack) && pack.ContainerId == self);

    /// <summary>The nearest object in view whose name contains <paramref name="name"/>.</summary>
    private WorldObject? Nearest(string name) =>
        _markers.Values
            .Where(m => m.Object.Guid != _client.PlayerGuid && m.Object.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => DistanceTo(m.Object) ?? float.MaxValue)
            .Select(m => m.Object)
            .FirstOrDefault();

    // ------------------------------------------------------------------ helpers

    private void RefreshHint()
    {
        if (_target is null) return;
        _client.Motions.TryGetValue(_target.Guid, out var motion);
        _hud.SetTargetHint(Interactions.UseHint(_target, motion));
    }

    private float? DistanceTo(WorldObject obj)
    {
        if (_client.PlayerGuid is not { } self || !_markers.TryGetValue(self, out var me) || !_markers.TryGetValue(obj.Guid, out var it))
            return null;
        return me.GlobalPosition.DistanceTo(it.GlobalPosition);
    }

    private void Say(string text)
    {
        if (text != "") _hud.OnChat(new ChatLine(ChatMessageType.System, "", text));
    }
}
