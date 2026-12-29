using System.Collections.Concurrent;
using AcClient.Core.Dat;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Appraisal;
using Godot;
using Virindi.Ui.Combat;
using Virindi.Ui.Inventory;

namespace Virindi.Ui.Inspect;

/// <summary>
/// Appraising things. <see cref="Inspect"/> (right-click an item) asks the server, prints a
/// one-line summary to your own chat (the item's name a link back to it) and pops up the full
/// inspect window; <see cref="Open"/> (that link) just shows the window. Nothing goes to other players.
/// </summary>
public partial class InspectController : Node
{
    private readonly GameClient _client;
    private readonly Hud.Hud _hud;
    private readonly SpellData? _spells;
    private readonly ItemIcons? _icons;
    private readonly ConcurrentQueue<Action> _mainThread = new();
    private readonly Dictionary<uint, (bool Window, bool Chat)> _pending = new(); // what each asked-for appraisal is wanted for
    private ItemInspectWindow _window = null!;
    private CreatureInspectWindow _creatureWindow = null!;
    private readonly AcClient.Core.Dat.Strings.CharacterTitles? _titles;

    public InspectController(GameClient client, Hud.Hud hud, DatCollection? dats, ItemIcons? icons)
    {
        Name = "Inspect";
        _client = client;
        _hud = hud;
        _spells = dats is null ? null : SpellData.For(dats);
        _icons = icons;
        _titles = dats?.Titles;
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Layer = 3 };
        AddChild(layer);
        _window = new ItemInspectWindow { Visible = false, Position = new Vector2(420, 140) };
        _window.MayInscribe = a => _client.Objects.TryGetValue(a.Guid, out var item) && _client.Inventory.PlayerGuid is var me and not 0
            && Inscribing.May(item, a, _client.Inventory.IsCarried(a.Guid) || item.WielderId == me, MyName);
        _window.Inscribe = (guid, words) =>
        {
            try { _client.SendAction(seq => Inscribing.Set(seq, guid, words)); }
            catch (InvalidOperationException) { return; } // not connected
            Open(guid); // the server sends no answer to it: appraise again to show what it kept
        };
        layer.AddChild(_window);
        _creatureWindow = new CreatureInspectWindow { Visible = false, Position = new Vector2(420, 140) };
        layer.AddChild(_creatureWindow);
        _client.Appraised += OnAppraised;
        _hud.Chat.ItemClicked += Open;
    }

    public override void _ExitTree()
    {
        _client.Appraised -= OnAppraised;
        _hud.Chat.ItemClicked -= Open;
    }

    public override void _Process(double delta)
    {
        while (_mainThread.TryDequeue(out var action)) action();
        // The XP of a worn Aetheria or cloak grows as you hunt: keep an open window current.
        if (!_window.Visible || (_xpAge += delta) < 5) return;
        _xpAge = 0;
        if (!_client.Appraisals.TryGetValue(_window.Shown, out var shown) || ItemLevel.Of(shown) is not { IsMax: false }) return;
        try { _client.Appraise(_window.Shown); } catch (InvalidOperationException) { /* not connected */ }
    }

    private double _xpAge;

    /// <summary>Appraises an item: its one-line summary to your chat, and the inspect window.</summary>
    /// <summary>Closes the item and creature inspect windows (Esc); false if neither was open.</summary>
    public bool CloseWindows()
    {
        bool any = _window.Visible || _creatureWindow.Visible;
        _window.Visible = _creatureWindow.Visible = false;
        return any;
    }

    public void Inspect(uint guid)
    {
        if (_client.Appraisals.TryGetValue(guid, out var known)) ShowWindow(known);
        Request(guid, window: true, chat: true);
    }

    /// <summary>Appraises an item and prints its one-line summary to your chat only.</summary>
    public void Summarize(uint guid) => Request(guid, window: false, chat: true);

    /// <summary>Opens the inspect window on an item (at once if it was appraised before; refreshed when the answer comes).</summary>
    public void Open(uint guid)
    {
        if (_client.Appraisals.TryGetValue(guid, out var known)) ShowWindow(known);
        Request(guid, window: true, chat: false);
    }

    /// <summary>The player asked to identify an object (the inspect window, a chat summary): Mag-Tools' item info listens.</summary>
    public static event Action<uint>? UserAppraising;

    private void Request(uint guid, bool window, bool chat)
    {
        UserAppraising?.Invoke(guid);
        var before = _pending.TryGetValue(guid, out var p) ? p : default;
        _pending[guid] = (window || before.Window, chat || before.Chat);
        try { _client.Appraise(guid); }
        catch (Exception e) { _hud.OnChat(new ChatLine(ChatMessageType.System, "", $"Couldn't appraise that: {e.Message}")); }
    }

    // Network thread -> main thread.
    private void OnAppraised(ItemAppraisal a) => _mainThread.Enqueue(() => Arrived(a));

    private void Arrived(ItemAppraisal a)
    {
        _pending.Remove(a.Guid, out var wanted);
        bool showing = IsCreature(a) ? _creatureWindow.Visible && _creatureWindow.Shown == a.Guid : _window.Visible && _window.Shown == a.Guid;
        if (wanted.Window || showing) ShowWindow(a);
        if (wanted.Chat)
        {
            string name = NameOf(a);
            string line = IsCreature(a) ? CreatureSheet.Summary(a, name, IsPlayer(a)) : AppraisalText.Summary(a, name, SpellName);
            _hud.OnChat(new ChatLine(ChatMessageType.System, "", line, Item: a.Guid, ItemName: name));
        }
    }

    /// <summary>People, NPCs and monsters get their own card; everything else the item card.</summary>
    private bool IsCreature(ItemAppraisal a) =>
        _client.Objects.TryGetValue(a.Guid, out var obj) ? obj.IsCreature : a.Creature is not null;

    private bool IsPlayer(ItemAppraisal a) => _client.Objects.TryGetValue(a.Guid, out var obj) && obj.IsPlayer;

    private void ShowWindow(ItemAppraisal a)
    {
        if (IsCreature(a))
        {
            _creatureWindow.Show(a, NameOf(a), IsPlayer(a), id => _titles?.Name(id) ?? $"Title {id}");
            _creatureWindow.MoveToFront();
            return;
        }
        _client.Objects.TryGetValue(a.Guid, out var obj);
        _window.Show(a, NameOf(a), obj is null ? null : _icons?.For(obj), SpellName, id => _spells?.Tile(id));
        _window.MoveToFront();
    }

    private string NameOf(ItemAppraisal a) =>
        _client.Objects.TryGetValue(a.Guid, out var obj) && obj.Name.Length > 0 ? obj.Name : a.String(Prop.Str.Name) ?? "Something";

    private string MyName => _client.Objects.TryGetValue(_client.Inventory.PlayerGuid, out var me) ? me.Name : "";

    private string? SpellName(uint id) => _spells?.Spell(id)?.Name;
}
