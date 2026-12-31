using System.Net;
using System.Numerics;
using System.Net.Sockets;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.World;

namespace AcClient.Core.Session;

public enum ClientStage
{
    Disconnected,
    Connecting,
    CharacterSelect,
    EnteringWorld,
    InWorld,
}

/// <summary>
/// The game-level client: logs in, picks a character, enters the world, and turns server
/// messages into events a front end (console now, Godot later) can show. All events are
/// raised on the network thread; a UI should marshal them onto its own thread.
/// </summary>
public sealed class GameClient : IAsyncDisposable
{
    private readonly IClientLog _log;
    private NetSession? _net;
    private uint _gameActionSequence;
    private uint? _pendingCharacterId;
    private bool _datCheckDone;
    private TaskCompletionSource<CharacterList>? _characterListReady;
    private TaskCompletionSource<uint>? _inWorld;

    public GameClient(IClientLog? log = null) => _log = log ?? IClientLog.Null;

    public ClientStage Stage { get; private set; } = ClientStage.Disconnected;
    public string Account { get; private set; } = "";
    /// <summary>The address logged in to, as the player gave it.</summary>
    public string Host { get; private set; } = "";
    public CharacterList? Characters { get; private set; }
    public ServerName? Server { get; private set; }
    public uint? PlayerGuid { get; private set; }

    /// <summary>Previews with no server: puts these in the world, the first as the player.</summary>
    public void Pretend(params WorldObject[] objects)
    {
        if (_net is not null) throw new InvalidOperationException("There is a real game.");
        PlayerGuid = objects[0].Guid;
        Inventory.PlayerGuid = objects[0].Guid;
        foreach (var o in objects) { _objects[o.Guid] = o; Inventory.OnObjectCreated(o); ObjectAdded?.Invoke(o); }
    }
    public int ObjectsSeen => _objects.Count;

    /// <summary>The server's game clock in seconds (see <see cref="NetSession.ServerTime"/>); NaN when unknown.</summary>
    public double ServerTime => _net?.ServerTime ?? double.NaN;

    /// <summary>Everything the server has described, keyed by guid. Safe to read from any thread; Values and Keys are copies.</summary>
    public IReadOnlyDictionary<uint, WorldObject> Objects => _objects;
    public WorldObject? Player => PlayerGuid is { } g && _objects.TryGetValue(g, out var p) ? p : null;
    public CharacterSheet Sheet { get; private set; } = new();

    /// <summary>
    /// The full character sheet (attributes, vitals, skills, XP, credits) for the character window;
    /// raises <see cref="World.Character.CharacterStats.CharacterChanged"/> on the network thread.
    /// </summary>
    public World.Character.CharacterStats Character { get; private set; } = new();

    /// <summary>Spends <paramref name="xp"/> on an attribute (the server works out the ranks). Any thread.</summary>
    public void RaiseAttribute(World.Character.AttributeId attribute, uint xp) =>
        Net.Send(World.Character.CharacterMessages.RaiseAttribute(NextAction(), attribute, xp));

    /// <summary>Spends <paramref name="xp"/> on a vital's maximum. Any thread.</summary>
    public void RaiseVital(World.Character.VitalId vital, uint xp) =>
        Net.Send(World.Character.CharacterMessages.RaiseVital(NextAction(), vital, xp));

    /// <summary>Spends <paramref name="xp"/> on a trained or specialised skill. Any thread.</summary>
    public void RaiseSkill(uint skill, uint xp) =>
        Net.Send(World.Character.CharacterMessages.RaiseSkill(NextAction(), skill, xp));

    /// <summary>Trains an untrained skill for <paramref name="credits"/> skill credits (its trained cost). Any thread.</summary>
    public void TrainSkill(uint skill, int credits) =>
        Net.Send(World.Character.CharacterMessages.TrainSkill(NextAction(), skill, credits));

    // Written on the network thread, read and copied on the main one.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, WorldObject> _objects = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, MotionState> _motions = new();
    private readonly Dictionary<uint, MotionSequences> _sequences = new();
    private readonly Dictionary<uint, ushort> _movementSequences = new();
    // Objects whose timestamps are known, with the number of their last position update (null before the first).
    private readonly Dictionary<uint, ushort?> _positionSequences = new();
    private readonly object _sequenceLock = new();
    private volatile bool _teleporting;

    /// <summary>What each object is doing (stance, movement commands), keyed by guid. Safe to read from any thread.</summary>
    public IReadOnlyDictionary<uint, MotionState> Motions => _motions;

    /// <summary>
    /// The player's physics timestamps as last reported by the server; movement messages echo
    /// them. Safe to read from any thread.
    /// </summary>
    public MotionSequences PlayerSequences
    {
        get
        {
            lock (_sequenceLock)
                return PlayerGuid is { } g && _sequences.TryGetValue(g, out var s) ? s : default;
        }
    }

    /// <summary>
    /// True between a PlayerTeleport and the UpdatePosition that lands the player; local
    /// prediction should pause meanwhile. Safe to read from any thread.
    /// </summary>
    public bool IsTeleporting => _teleporting;

    /// <summary>Environment.TickCount64 when the last teleport landed; 0 before any.</summary>
    public long TeleportEndedAt { get; private set; }

    public event Action<ClientStage>? StageChanged;
    public event Action<ChatLine>? Chat;
    /// <summary>Your allegiance's monarch, yourself perhaps; 0 when you are in none.</summary>
    public uint MonarchGuid
    {
        get
        {
            if (Social.Allegiance is { IsMember: true, Monarch: { } monarch }) return monarch.Guid;
            return PlayerGuid is { } me && Objects.TryGetValue(me, out var player) ? player.Details.MonarchId : 0;
        }
    }

    /// <summary>
    /// Whether a house (by the guid the dats give its cells) keeps you out. False for one the server
    /// hasn't told of: it says no itself then.
    /// </summary>
    public bool HouseRefuses(uint house)
    {
        if (PlayerGuid is not { } me || !Objects.TryGetValue(house, out var o) || o.Details.HouseRestrictions is not { } who) return false;
        if (Objects.TryGetValue(me, out var player) && (player.DescriptionFlags & World.Interaction.ObjectDescriptionFlags.ImmuneCellRestrictions) != 0) return false;
        return !who.Allows(o.Details.HouseOwner, me, MonarchGuid);
    }

    /// <summary>The answer to <see cref="QueryItemMana"/>: the item, and how full its mana is (0 to 1), null when it has none.</summary>
    public event Action<uint, float?>? ItemManaUpdated;

    /// <summary>The server's pop-up messages waiting to be shown; they are in chat already.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Popups { get; } = new();

    /// <summary>An object was created or re-described.</summary>
    public event Action<WorldObject>? ObjectAdded;
    /// <summary>An object moved; its <see cref="WorldObject.Position"/> is already updated.</summary>
    public event Action<WorldObject>? ObjectMoved;
    public event Action<uint>? ObjectRemoved;
    /// <summary>The player's name, level or vitals changed.</summary>
    public event Action<CharacterSheet>? SheetChanged;
    public event Action<string>? Disconnected;

    /// <summary>An object's motion (stance, movement commands) changed; <see cref="Motions"/> is already updated.</summary>
    public event Action<uint, MotionState>? ObjectMotionChanged;
    /// <summary>
    /// The server ordered an object to move to or turn toward something (guid, kind, target):
    /// for the player this comes before a use (walk into reach, face the NPC) and the server
    /// waits for the client to carry it out.
    /// </summary>
    public event Action<uint, MovementType, MotionTarget>? ObjectMoveToOrdered;
    /// <summary>An object's velocity and spin were set (jumps, knock-backs): guid, velocity, omega (AC axes).</summary>
    public event Action<uint, Vector3, Vector3>? ObjectVectorChanged;
    /// <summary>The server started teleporting the player (portal, recall). Ends at the next player UpdatePosition.</summary>
    public event Action? PlayerTeleportStarted;
    /// <summary>The player arrived after a teleport; the client has told the server it left portal space.</summary>
    public event Action<Position>? PlayerTeleportEnded;
    /// <summary>A health query was answered: guid and health as a fraction 0..1.</summary>
    public event Action<uint, float>? HealthUpdated;
    /// <summary>The server played a sound on an object (0xF750): guid, sound type (Dat.Sound.SoundType), volume 0..1. Network thread.</summary>
    public event Action<uint, uint, float>? SoundPlayed;

    /// <summary>
    /// An object's physics state (SetState: doors turn ethereal while open) or lock state
    /// changed; the <see cref="WorldObject"/> is already updated. Network thread.
    /// </summary>
    public event Action<WorldObject>? ObjectStateChanged;
    /// <summary>The server finished a use (UseDone): the WeenieError code, 0 for success. Network thread.</summary>
    public event Action<uint>? UseDone;

    /// <summary>An object was re-dressed (clothing, colours, parts). Network thread.</summary>
    public event Action<uint, AcClient.Core.World.Appearance.ObjDesc>? ObjectAppearanceChanged;
    /// <summary>An item was put in or taken out of someone's hand (ParentEvent / PickupEvent).</summary>
    public event Action<WorldObject>? ObjectHeldChanged;

    /// <summary>PlayScriptId (0xF754): play physics script (0x33…) on an object: guid, script id.</summary>
    public event Action<uint, uint>? ScriptPlayed;

    /// <summary>PlayEffect (0xF755): play a script type (PlayScript enum) through the object's script table: guid, type, intensity.</summary>
    public event Action<uint, uint, float>? EffectPlayed;

    /// <summary>Raised for messages the client does not handle yet: useful while building it out.</summary>
    public event Action<GameMessage>? UnhandledMessage;

    /// <summary>Every message from the server, before anything here has read it. Network thread.</summary>
    public event Action<GameMessage>? MessageReceived;

    /// <summary>The player's learned spells and spell bars. Thread-safe.</summary>
    public World.Combat.Spellbook Spellbook { get; private set; } = new();
    /// <summary>The spell book or a spell bar changed (PlayerDescription, MagicUpdateSpell, MagicRemoveSpell, favourites). Network thread, or the caller's thread for local bar edits.</summary>
    public event Action? SpellbookChanged;

    /// <summary>The spells in effect on the player (buffs, debuffs, vitae, cooldowns).</summary>
    public World.Combat.EnchantmentRegistry Enchantments { get; private set; } = new();

    /// <summary>Raised on the network thread when <see cref="Enchantments"/> changes.</summary>
    public event Action? EnchantmentsChanged;
    /// <summary>A hit, miss, evade, kill or death; its text is also sent to <see cref="Chat"/>. Network thread.</summary>
    public event Action<World.Combat.CombatNotice>? CombatNotice;
    /// <summary>The server started a requested attack (CombatCommenceAttack). Network thread.</summary>
    public event Action? AttackCommenced;
    /// <summary>An attack finished (AttackDone): the WeenieError code, 0 for success. Network thread.</summary>
    public event Action<uint>? AttackDone;

    // ------------------------------------------------------------------ flow

    /// <summary>
    /// Connects and logs in. Completes with the character list once the server has also
    /// finished its DAT check, which is the point the retail client shows character select.
    /// </summary>
    public async Task<CharacterList> LoginAsync(string host, int port, string account, string password, CancellationToken ct = default)
    {
        if (_net is not null) throw new InvalidOperationException("Already connected.");

        var address = await ResolveAsync(host, ct);
        Account = account;
        Host = host;
        Character.LevelsGoOn = Servers.DreamWeave.Is(Host, Server?.Name);
        _characterListReady = new TaskCompletionSource<CharacterList>(TaskCreationOptions.RunContinuationsAsynchronously);

        _net = new NetSession(new IPEndPoint(address, port), _log);
        _net.MessageReceived += OnMessage;
        _net.Disconnected += OnDisconnected;

        SetStage(ClientStage.Connecting);
        _log.Info($"Connecting to {host} ({address}:{port}) as {account}...");
        await _net.ConnectAsync(account, password, ct);

        using var reg = ct.Register(() => _characterListReady.TrySetCanceled(ct));
        return await _characterListReady.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }

    private TaskCompletionSource<CharacterCreateResponse>? _creating;

    /// <summary>
    /// Sends a new character to the server from character select. Completes with its verdict;
    /// on success the character is added to <see cref="Characters"/>.
    /// </summary>
    public async Task<CharacterCreateResponse> CreateCharacterAsync(CharacterCreateRequest request, CancellationToken ct = default)
    {
        if (Stage != ClientStage.CharacterSelect) throw new InvalidOperationException($"Cannot create a character from {Stage}.");
        _creating = new TaskCompletionSource<CharacterCreateResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slot = request with { Slot = request.Slot != 0 ? request.Slot : Characters?.Characters.Count ?? 0 };
        Net.Send(CharacterCreation.Build(Characters?.Account ?? Account, slot));
        using var reg = ct.Register(() => _creating.TrySetCanceled(ct));
        return await _creating.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }

    private sealed record PendingChange(uint Id, TaskCompletionSource<CharacterChange> Done);
    private PendingChange? _deleting, _restoring;

    /// <summary>
    /// Asks the server to delete a character, from character select. The server marks it for deletion
    /// and sends a new list; it can be restored until the server's waiting period is over (an hour
    /// unless the server changed it).
    /// </summary>
    public Task<CharacterChange> DeleteCharacterAsync(uint characterId, CancellationToken ct = default)
    {
        CheckCanChange("delete");
        // The server goes by the position in the list it sent, so find it by id at the last moment.
        var list = Characters!;
        int slot = list.Characters.ToList().FindIndex(c => c.Id == characterId);
        if (slot < 0) throw new InvalidOperationException("That character is not on this account.");
        var done = new TaskCompletionSource<CharacterChange>(TaskCreationOptions.RunContinuationsAsynchronously);
        _deleting = new(characterId, done);
        Net.Send(CharacterDeletion.Delete(list.Account, slot));
        return AnswerAsync(done, () => _deleting = null, ct);
    }

    /// <summary>Takes back a deletion while the server still allows it.</summary>
    public Task<CharacterChange> RestoreCharacterAsync(uint characterId, CancellationToken ct = default)
    {
        CheckCanChange("restore");
        var done = new TaskCompletionSource<CharacterChange>(TaskCreationOptions.RunContinuationsAsynchronously);
        _restoring = new(characterId, done);
        Net.Send(CharacterDeletion.Restore(characterId));
        return AnswerAsync(done, () => _restoring = null, ct);
    }

    private void CheckCanChange(string what)
    {
        if (Stage != ClientStage.CharacterSelect || Characters is null) throw new InvalidOperationException($"Cannot {what} a character from {Stage}.");
        if (_deleting is not null || _restoring is not null) throw new InvalidOperationException("The server is still busy with the last change.");
    }

    private static async Task<CharacterChange> AnswerAsync(TaskCompletionSource<CharacterChange> done, Action finished, CancellationToken ct)
    {
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(30), ct); }
        catch (TimeoutException) { return CharacterChange.NoAnswer; }
        finally { finished(); }
    }

    private TaskCompletionSource<bool>? _loggingOff;

    /// <summary>
    /// Logs the character out and goes back to character select on the same connection. The server
    /// plays the logout (about 6 seconds), then confirms with CharacterLogOff and a fresh character
    /// list; the character's state is cleared so the next one starts clean.
    /// </summary>
    public async Task LogOutToCharacterSelectAsync(CancellationToken ct = default)
    {
        if (Stage != ClientStage.InWorld) throw new InvalidOperationException($"Cannot log out from {Stage}.");
        var done = _loggingOff ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Net.Send(ClientMessages.CharacterLogOff());
        using var reg = ct.Register(() => done.TrySetCanceled(ct));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }

    /// <summary>True between asking to log out and the server confirming it.</summary>
    public bool LoggingOut => _loggingOff is not null;

    /// <summary>Forgets the character that just logged out: its objects, sheet, spells, buffs, inventory and social state.</summary>
    private void ForgetCharacter()
    {
        _objects.Clear();
        _motions.Clear();
        lock (_sequenceLock) { _sequences.Clear(); _positionSequences.Clear(); }
        _movementSequences.Clear();
        Appraisals.Clear();
        Questions.Clear();
        CharacterOptions1 = null;
        CharacterOptions2 = null;
        LastOutsideDeath = null;
        PlayerGuid = null;
        Popups.Clear();
        _pendingCharacterId = null;
        _teleporting = false;
        Vendor = null;
        Sheet = new();
        Character = new() { LevelsGoOn = Servers.DreamWeave.Is(Host, Server?.Name) };
        Spellbook = new();
        Enchantments = new();
        Social = new();
        Contracts = new();
        Components = new();
        Shortcuts = new();
        Inventory = new();
    }

    /// <summary>Enters the world as the given character. Completes with the player's guid.</summary>
    public async Task<uint> EnterWorldAsync(uint characterId, CancellationToken ct = default)
    {
        if (Stage != ClientStage.CharacterSelect) throw new InvalidOperationException($"Cannot enter the world from {Stage}.");

        _pendingCharacterId = characterId;
        _inWorld = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetStage(ClientStage.EnteringWorld);
        Net.Send(ClientMessages.CharacterEnterWorldRequest());

        using var reg = ct.Register(() => _inWorld.TrySetCanceled(ct));
        return await _inWorld.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }

    /// <summary>Asks the server to change stance; it picks the matching animation for what you wield.</summary>
    public void SetCombatMode(CombatMode mode)
    {
        Net.Send(ClientMessages.ChangeCombatMode(NextAction(), mode));
        CombatModeSent?.Invoke(mode);
    }

    /// <summary>
    /// A stance change was asked of the server, by the player or by LifeTank: the combat UI
    /// follows it either way. Raised on the caller's thread.
    /// </summary>
    public event Action<CombatMode>? CombatModeSent;

    public void Say(string text) => Net.Send(ClientMessages.Talk(NextAction(), text));

    public void Tell(string target, string text) => Net.Send(ClientMessages.Tell(NextAction(), target, text));

    /// <summary>Fellowship, friends, squelches and TurbineChat rooms (see <see cref="World.Social.SocialState"/>).</summary>
    public World.Social.SocialState Social { get; private set; } = new();

    /// <summary>How many of each spell component the character keeps (the components panel).</summary>
    public World.Inventory.DesiredComponents Components { get; private set; } = new();

    /// <summary>Sets how many of a component to keep, here and on the server; 0 takes it off the list.</summary>
    public void KeepComponents(uint wcid, int amount)
    {
        if (Components.Set(wcid, amount)) SendAction(seq => World.Inventory.DesiredComponents.SetMessage(seq, wcid, amount));
    }

    /// <summary>
    /// Burden units the character carries at 100%, with buffs on Strength and the Might of the
    /// Seventh Mule augmentations; 0 until the server has sent the character.
    /// </summary>
    public int BurdenCapacity
    {
        get
        {
            var stats = Character;
            lock (stats.SyncRoot)
                return stats.Loaded
                    ? World.Inventory.Burden.Capacity(World.Combat.BuffedSkills.Attribute(stats, World.Character.AttributeId.Strength, Enchantments),
                        stats.Int(World.Inventory.Burden.AugmentationProperty) ?? 0)
                    : 0;
        }
    }

    /// <summary>The contracts the character holds (the quests panel's Contracts tab).</summary>
    public World.Quests.ContractBook Contracts { get; private set; } = new();

    /// <summary>Sends a game action built with the next action sequence number (chat and social commands). Any thread.</summary>
    public void SendAction(Func<uint, GameMessage> build) => Net.Send(build(NextAction()));

    /// <summary>Sends a message that is not a game action (TurbineChat). Any thread.</summary>
    public void SendMessage(GameMessage message) => Net.Send(message);

    /// <summary>Reports a change of movement keys, with where the player is now. Any thread.</summary>
    public void SendMoveToState(RawMotionState motion, Position position, bool contact = true)
    {
        if (!CanMove) return;
        Net.Send(MovementMessages.MoveToState(NextAction(), motion, position, PlayerSequences, contact));
    }

    /// <summary>Reports where the player is (sent about once a second while moving). Any thread.</summary>
    public void SendAutonomousPosition(Position position, bool contact = true)
    {
        if (!CanMove) return;
        Net.Send(MovementMessages.AutonomousPosition(NextAction(), position, PlayerSequences, contact));
    }

    /// <summary>Starts a jump: power 0..1 and launch velocity (AC axes, m/s). Any thread.</summary>
    public void SendJump(float extent, Vector3 velocity)
    {
        if (!CanMove) return;
        Net.Send(MovementMessages.Jump(NextAction(), extent, velocity, PlayerSequences));
    }

    /// <summary>Asks for an object's health; the answer arrives as <see cref="HealthUpdated"/>.</summary>
    /// <summary>Asks for the player's allegiance (monarch, patron, vassals); the answer is AllegianceUpdate.</summary>
    public void RequestAllegiance() => Net.Send(ClientMessages.AllegianceUpdateRequest(NextAction()));

    /// <summary>Shows a collected title with the player's name; the server answers with UpdateTitle.</summary>
    public void SetTitle(uint title) => Net.Send(ClientMessages.SetTitle(NextAction(), title));

    /// <summary>The shortcut (quick) bar, as the server keeps it.</summary>
    public World.Combat.Shortcuts Shortcuts { get; private set; } = new();

    /// <summary>Puts <paramref name="objectId"/> in quick bar slot <paramref name="index"/> (0-17), replacing what was there; the server saves it.</summary>
    public void SetShortcut(int index, uint objectId)
    {
        if (Shortcuts[index] is not null) Net.Send(ClientMessages.RemoveShortcut(NextAction(), index));
        Net.Send(ClientMessages.AddShortcut(NextAction(), index, objectId));
        Shortcuts.Set(new World.Combat.Shortcuts.Entry(index, objectId, 0, 0));
    }

    public void ClearShortcut(int index)
    {
        if (!Shortcuts.Clear(index)) return;
        Net.Send(ClientMessages.RemoveShortcut(NextAction(), index));
    }

    /// <summary>Asks how full a carried item's mana is; <see cref="ItemManaUpdated"/> brings the answer.</summary>
    public void QueryItemMana(uint guid) => Net.Send(ClientMessages.QueryItemMana(NextAction(), guid));

    public void QueryHealth(uint guid) => Net.Send(ClientMessages.QueryHealth(NextAction(), guid));

    /// <summary>Asks the server to appraise an object; the answer arrives as <see cref="Appraised"/> and is kept in <see cref="Appraisals"/>.</summary>
    public void Appraise(uint guid) => Net.Send(ClientMessages.IdentifyObject(NextAction(), guid));

    /// <summary>The latest appraisal of each object (network thread writes, so read on the main thread after <see cref="Appraised"/>).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<uint, World.Appraisal.ItemAppraisal> Appraisals { get; } = new();

    /// <summary>An appraisal arrived (IdentifyObjectResponse). Network thread.</summary>
    public event Action<World.Appraisal.ItemAppraisal>? Appraised;

    /// <summary>
    /// Uses an object: opens or closes a door, talks to an NPC, enters a portal, pulls a lever.
    /// The server walks the player there if needed and answers with <see cref="UseDone"/>. Any thread.
    /// </summary>
    public void Use(uint guid)
    {
        _lastUsed = guid;
        _lastUsedAt = Environment.TickCount64;
        Net.Send(ClientMessages.Use(NextAction(), guid));
    }

    /// <summary>Uses one object on another, e.g. a key or lockpick (<paramref name="source"/>) on a door. Any thread.</summary>
    /// <summary>The shop of the vendor last approached (ApproachVendor); null when none is open.</summary>
    public World.Inventory.VendorInfo? Vendor { get; private set; }

    /// <summary>A vendor's shop arrived (on use, and again after each purchase or sale). Network thread.</summary>
    public event Action<World.Inventory.VendorInfo>? VendorOpened;

    /// <summary>Forgets the open shop (the window closed).</summary>
    public void CloseVendor() => Vendor = null;

    public void VendorBuy(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items, uint currency = 0) =>
        Net.Send(ClientMessages.VendorBuy(NextAction(), vendor, items, currency));

    public void VendorSell(uint vendor, IReadOnlyList<(uint Amount, uint Item)> items) =>
        Net.Send(ClientMessages.VendorSell(NextAction(), vendor, items));

    public void UseWithTarget(uint source, uint target)
    {
        _lastUseSource = source;
        _lastUnlockTarget = target;
        Net.Send(ClientMessages.UseWithTarget(NextAction(), source, target));
    }

    private volatile uint _lastUsed, _lastUnlockTarget, _lastUseSource;
    private long _lastUsedAt;

    /// <summary>
    /// The portal used for the teleport in progress or just ended (its name), or "" when the
    /// teleport didn't come from using a portal (a recall, a gem, a summons).
    /// </summary>
    public string TeleportPortalName { get; private set; } = "";

    /// <summary>The character's first options word (from the PlayerDescription), or null before one came.</summary>
    public uint? CharacterOptions1 { get; private set; }
    /// <summary>The second options word, or null when none came.</summary>
    public uint? CharacterOptions2 { get; private set; }

    /// <summary>Where the character's corpse fell the last time they died outdoors; null when never.</summary>
    public Position? LastOutsideDeath { get; private set; }

    /// <summary>A character option changed (a PlayerDescription, or one set here).</summary>
    public event Action? CharacterOptionsChanged;

    /// <summary>Whether a character option is on; null before the server said.</summary>
    public bool? Option(World.Character.CharacterOption option) =>
        World.Character.CharacterOptions.Read(option, CharacterOptions1, CharacterOptions2);

    /// <summary>Turns a character option on or off (kept on the server with the character).</summary>
    public void SetOption(World.Character.CharacterOption option, bool on)
    {
        SendAction(seq => World.Character.CharacterOptions.SetSingle(seq, option, on));
        (CharacterOptions1, CharacterOptions2) = World.Character.CharacterOptions.With(option, on, CharacterOptions1, CharacterOptions2);
        CharacterOptionsChanged?.Invoke();
    }

    /// <summary>"Use crafting chance of success dialog": the server asks first, with the chance, before a craft. Null before login.</summary>
    public bool? CraftChanceDialog => Option(World.Character.CharacterOption.AskBeforeCrafting);

    /// <summary>Turns the crafting chance question on or off.</summary>
    public void SetCraftChanceDialog(bool on) => SetOption(World.Character.CharacterOption.AskBeforeCrafting, on);

    /// <summary>The server's open yes/no questions (tinkering chances, fellowship invites...).</summary>
    public World.Interaction.ServerQuestions Questions { get; } = new();

    /// <summary>Answers a server question (ConfirmationResponse 0x0275: kind, context, yes) and closes it.</summary>
    public void AnswerQuestion(uint kind, uint context, bool yes)
    {
        Questions.Close(kind, context);
        SendAction(seq => ClientMessages.GameAction(seq, (GameActionType)World.Interaction.ServerQuestions.ResponseAction,
            w => w.Write(kind).Write(context).Write(yes ? 1u : 0u)));
    }

    /// <summary>Learns lock state from what the server says after a use ("The Door is locked!").</summary>
    /// <summary>When the server last sent a chat line of its own (Environment.TickCount64).</summary>
    private long _serverLineAt = long.MinValue / 2;

    private void NoteUseFeedback(string text)
    {
        var used = _objects.GetValueOrDefault(_lastUsed);
        var unlocked = _objects.GetValueOrDefault(_lastUnlockTarget);
        if (World.Interaction.Interactions.ApplyFeedback(text, used, unlocked) is { } changed)
            ObjectStateChanged?.Invoke(changed);
    }

    /// <summary>
    /// Attacks <paramref name="target"/> at a height with power (melee) or accuracy (missile)
    /// 0..1. The server answers with <see cref="AttackCommenced"/> and later <see cref="AttackDone"/>. Any thread.
    /// </summary>
    public void Attack(uint target, World.Combat.AttackHeight height, float power, bool missile = false) =>
        Net.Send(missile
            ? World.Combat.CombatMessages.MissileAttack(NextAction(), target, height, power)
            : World.Combat.CombatMessages.MeleeAttack(NextAction(), target, height, power));

    /// <summary>Stops a repeating attack. Any thread.</summary>
    public void CancelAttack() => Net.Send(World.Combat.CombatMessages.CancelAttack(NextAction()));

    /// <summary>
    /// Casts a spell: at <paramref name="target"/>, or untargeted (self buffs, rings) when null.
    /// The server ends the cast with <see cref="UseDone"/>. Any thread.
    /// </summary>
    public void Cast(uint spellId, uint? target = null)
    {
        _lastCast = spellId;
        Net.Send(target is { } t
            ? World.Combat.CombatMessages.CastTargeted(NextAction(), t, spellId)
            : World.Combat.CombatMessages.CastUntargeted(NextAction(), spellId));
    }

    private volatile uint _lastCast;

    /// <summary>
    /// Words a refusal for missing components with the spell's name and what it lacks, from its id; null
    /// for the server's own words. Set by whoever has the spell table. Called on the network thread.
    /// </summary>
    public Func<uint, string?>? ComponentRefusal { get; set; }

    /// <summary>Puts a spell on spell bar <paramref name="bar"/> at a 0-based position (moving it if it is already there). Any thread.</summary>
    public void AddSpellFavorite(uint spellId, int position, int bar = 0)
    {
        if (Spellbook.Bar(bar).Contains(spellId))
        {
            // The server refuses a spell already on the bar, so take it off first.
            Net.Send(World.Combat.CombatMessages.RemoveSpellFavorite(NextAction(), spellId, (uint)bar));
        }
        int placed = Spellbook.PlaceOnBar(bar, position, spellId);
        Net.Send(World.Combat.CombatMessages.AddSpellFavorite(NextAction(), spellId, (uint)placed, (uint)bar));
        SpellbookChanged?.Invoke();
    }

    /// <summary>Takes a spell off spell bar <paramref name="bar"/>. Any thread.</summary>
    public void RemoveSpellFavorite(uint spellId, int bar = 0)
    {
        if (!Spellbook.RemoveFromBar(bar, spellId)) return;
        Net.Send(World.Combat.CombatMessages.RemoveSpellFavorite(NextAction(), spellId, (uint)bar));
        SpellbookChanged?.Invoke();
    }

    /// <summary>
    /// Deletes a learned spell from the spellbook for good, and takes it off the spell bars (the
    /// server would leave it on them). It leaves the book when the server answers. Any thread.
    /// </summary>
    public void DeleteSpell(uint spellId)
    {
        if (!Spellbook.Knows(spellId)) return;
        for (int bar = 0; bar < World.Combat.Spellbook.BarCount; bar++) RemoveSpellFavorite(spellId, bar);
        Net.Send(World.Combat.CombatMessages.RemoveSpell(NextAction(), spellId));
    }

    /// <summary>Makes several spell bar changes (a <see cref="World.Combat.SpellBarPlan"/>'s steps), reported as one. Any thread.</summary>
    public void ChangeSpellBars(IEnumerable<World.Combat.SpellBarStep> steps)
    {
        try
        {
            foreach (var step in steps)
            {
                if (Spellbook.RemoveFromBar(step.Bar, step.SpellId))
                    Net.Send(World.Combat.CombatMessages.RemoveSpellFavorite(NextAction(), step.SpellId, (uint)step.Bar));
                if (step.Position is not { } position) continue;
                int placed = Spellbook.PlaceOnBar(step.Bar, position, step.SpellId);
                Net.Send(World.Combat.CombatMessages.AddSpellFavorite(NextAction(), step.SpellId, (uint)placed, (uint)step.Bar));
            }
        }
        finally { SpellbookChanged?.Invoke(); }
    }

    // ------------------------------------------------------------------ inventory

    /// <summary>What the player carries and wears, and open ground containers. Thread-safe.</summary>
    public World.Inventory.PlayerInventory Inventory { get; private set; } = new();

    /// <summary>Anything in <see cref="Inventory"/> changed. Network thread.</summary>
    public event Action? InventoryChanged
    {
        add => Inventory.Changed += value;
        remove => Inventory.Changed -= value;
    }

    /// <summary>Moves an item into a container (the player's guid = main pack) at a slot. Any thread.</summary>
    public void MoveItem(uint item, uint container, int placement = 0) =>
        Net.Send(World.Inventory.InventoryMessages.PutItemInContainer(NextAction(), item, container, placement));

    /// <summary>Wields or wears an item in <paramref name="location"/> (one of its ValidLocations). Any thread.</summary>
    public void Wield(uint item, World.Inventory.EquipMask location) =>
        Net.Send(World.Inventory.InventoryMessages.GetAndWieldItem(NextAction(), item, location));

    /// <summary>Gives <paramref name="amount"/> of an item to a player or NPC. Any thread.</summary>
    public void Give(uint target, uint item, int amount) =>
        Net.Send(World.Inventory.InventoryMessages.GiveObject(NextAction(), target, item, Math.Max(1, amount)));

    /// <summary>Asks another player to trade. Any thread.</summary>
    public void OpenTrade(uint partner) => Net.Send(World.Trade.TradeMessages.Open(NextAction(), partner));
    /// <summary>Closes the trade window. Any thread.</summary>
    public void CloseTrade() => Net.Send(World.Trade.TradeMessages.Close(NextAction()));
    /// <summary>Puts an item in the trade. Any thread.</summary>
    public void AddToTrade(uint item) => Net.Send(World.Trade.TradeMessages.Add(NextAction(), item));
    /// <summary>Accepts the trade as it stands. Any thread.</summary>
    public void AcceptTrade(uint partner) => Net.Send(World.Trade.TradeMessages.Accept(NextAction(), partner));
    /// <summary>Takes back an acceptance. Any thread.</summary>
    public void DeclineTrade() => Net.Send(World.Trade.TradeMessages.Decline(NextAction()));
    /// <summary>Empties both sides of the trade. Any thread.</summary>
    public void ResetTrade() => Net.Send(World.Trade.TradeMessages.Reset(NextAction()));

    /// <summary>Drops an item at the player's feet. Any thread.</summary>
    public void Drop(uint item) => Net.Send(World.Inventory.InventoryMessages.DropItem(NextAction(), item));

    /// <summary>Splits <paramref name="amount"/> off a stack into a container slot. Any thread.</summary>
    public void SplitStack(uint stack, uint container, int placement, int amount) =>
        Net.Send(World.Inventory.InventoryMessages.StackableSplitToContainer(NextAction(), stack, container, placement, amount));

    /// <summary>Splits <paramref name="amount"/> off a stack onto the ground. Any thread.</summary>
    public void SplitStackToGround(uint stack, int amount) =>
        Net.Send(World.Inventory.InventoryMessages.StackableSplitTo3D(NextAction(), stack, amount));

    /// <summary>Moves <paramref name="amount"/> from one stack onto another of the same kind. Any thread.</summary>
    public void MergeStacks(uint from, uint to, int amount) =>
        Net.Send(World.Inventory.InventoryMessages.StackableMerge(NextAction(), from, to, amount));

    /// <summary>Closes a ground container (chest, corpse) the player is looking into. Any thread.</summary>
    public void CloseContainer(uint container)
    {
        Net.Send(World.Inventory.InventoryMessages.NoLongerViewingContents(NextAction(), container));
        Inventory.CloseContainer(container);
    }

    /// <summary>Applies an inventory message to <see cref="Inventory"/>; false if it is not one.</summary>
    private bool OnInventoryMessage(GameMessage m)
    {
        switch (m.Opcode)
        {
            case Opcode.InventoryRemoveObject:
                Inventory.Remove(World.Inventory.InventoryMessages.ReadInventoryRemoveObject(m));
                return true;
            case Opcode.SetStackSize:
            {
                var (item, size, value) = World.Inventory.InventoryMessages.ReadSetStackSize(m);
                Inventory.UpdateInt(item, World.Inventory.InventoryMessages.PropertyValue, value);
                Inventory.UpdateInt(item, World.Inventory.InventoryMessages.PropertyStackSize, size);
                return true;
            }
            case Opcode.PublicUpdatePropertyInt:
            {
                var (guid, property, value) = World.Inventory.InventoryMessages.ReadPublicUpdatePropertyInt(m);
                Inventory.UpdateInt(guid, property, value);
                return true;
            }
            case Opcode.PublicUpdateInstanceId:
            {
                var (guid, property, value) = World.Inventory.InventoryMessages.ReadPublicUpdateInstanceId(m);
                bool wasInWorld = _objects.TryGetValue(guid, out var obj) && obj.IsInWorld;
                if (property is World.Inventory.InventoryMessages.PropertyHouseOwner or World.Inventory.InventoryMessages.PropertyMonarch)
                {
                    if (obj is null) return true;
                    if (property == World.Inventory.InventoryMessages.PropertyMonarch) obj.Details.MonarchId = value;
                    else obj.Details.HouseOwner = value;
                    return true;
                }
                if (obj is not null && value != 0) Inventory.Track(obj);
                Inventory.UpdateInstanceId(guid, property, value);
                if (obj is not null) LeaveWorldIfHeld(obj, wasInWorld);
                return true;
            }
        }
        return false;
    }

    /// <summary>Applies an inventory game event; false if it is not one.</summary>
    private bool OnInventoryEvent(GameEventType type, ref PacketReader r)
    {
        switch (type)
        {
            case GameEventType.ViewContents:
            {
                var (container, items) = World.Inventory.InventoryMessages.ReadViewContents(ref r);
                if (_objects.TryGetValue(container, out var c)) Inventory.Track(c);
                foreach (var entry in items)
                    if (_objects.TryGetValue(entry.Guid, out var o)) Inventory.Track(o);
                Inventory.SetContents(container, items);
                return true;
            }
            case GameEventType.InventoryPutObjInContainer:
            {
                var (item, container, placement, kind) = World.Inventory.InventoryMessages.ReadPutObjInContainer(ref r);
                bool wasInWorld = _objects.TryGetValue(item, out var obj) && obj.IsInWorld;
                if (obj is not null) Inventory.Track(obj);
                Inventory.PutInContainer(item, container, placement, kind);
                if (obj is not null) LeaveWorldIfHeld(obj, wasInWorld);
                return true;
            }
            case GameEventType.WieldObject:
            {
                var (item, location) = World.Inventory.InventoryMessages.ReadWieldObject(ref r);
                bool wasInWorld = _objects.TryGetValue(item, out var obj) && obj.IsInWorld;
                if (obj is not null) Inventory.Track(obj);
                Inventory.Wield(item, location);
                if (obj is not null) LeaveWorldIfHeld(obj, wasInWorld);
                return true;
            }
            case GameEventType.InventoryPutObjectIn3D:
                Inventory.PutIn3D(World.Inventory.InventoryMessages.ReadGuid(ref r));
                return true;
            case GameEventType.CloseGroundContainer:
                Inventory.CloseContainer(World.Inventory.InventoryMessages.ReadGuid(ref r));
                return true;
            case GameEventType.InventoryServerSaveFailed:
            {
                var (item, error) = World.Inventory.InventoryMessages.ReadServerSaveFailed(ref r);
                string name = _objects.GetValueOrDefault(item)?.Name is { Length: > 0 } n ? n : "that";
                string why = error != 0 && World.Interaction.WeenieErrors.Describe(error) is { } known ? $" {known}" : error != 0 ? $" (error 0x{error:X4})" : "";
                // Attuned items stay with you: ACE refuses to drop them or hand them over.
                string text = error == World.Interaction.WeenieErrors.AttunedItem
                    ? $"{name} is attuned to you: it can't be dropped or given away."
                    : World.Interaction.WeenieErrors.WieldRefusal(error, name,
                          Appraisals.TryGetValue(item, out var known2) ? World.Appraisal.AppraisalText.WieldRequirements(known2) : [])
                      ?? $"You can't move {name} there.{why}";
                Chat?.Invoke(new ChatLine(ChatMessageType.System, "", text));
                Inventory.NotifyRefused();
                return true;
            }
        }
        return false;
    }

    /// <summary>An item picked up from the ground: its world marker must go, so it is re-announced (no longer in the world).</summary>
    private void LeaveWorldIfHeld(WorldObject obj, bool wasInWorld)
    {
        if (!wasInWorld || obj.IsInWorld) return;
        obj.Position = null;
        ObjectAdded?.Invoke(obj);
    }

    private bool CanMove => Stage == ClientStage.InWorld && !_teleporting && _net?.State == NetState.Connected;

    private uint NextAction() => Interlocked.Increment(ref _gameActionSequence);

    public void Disconnect()
    {
        if (_net is null) return;
        if (Stage == ClientStage.InWorld) _net.Send(ClientMessages.CharacterLogOff());
        _net.Disconnect();
    }

    private NetSession Net => _net ?? throw new InvalidOperationException("Not connected.");

    // ------------------------------------------------------------------ dispatch

    private void OnMessage(GameMessage m)
    {
        MessageReceived?.Invoke(m);
        // The character window's sheet watches every message (PlayerDescription, PrivateUpdate*); ignores the rest.
        // A level or attribute that changes shows on the player's frame at once.
        if (World.Character.CharacterMessages.Apply(m, Character)
            && (uint)m.Opcode is World.Character.CharacterMessages.PrivateUpdatePropertyInt or World.Character.CharacterMessages.PrivateUpdateAttribute
            && Sheet.Follow(Character)) SheetChanged?.Invoke(Sheet);
        switch (m.Opcode)
        {
            case Opcode.CharacterLogOff: // the server finished logging the character out
                ForgetCharacter();
                SetStage(ClientStage.CharacterSelect);
                var loggedOff = _loggingOff;
                _loggingOff = null;
                loggedOff?.TrySetResult(true);
                break;

            case Opcode.CharacterList:
                Characters = ServerMessages.ReadCharacterList(m);
                if (_deleting is { } deleted)
                    deleted.Done.TrySetResult(CharacterDeletion.AfterDelete(Characters, deleted.Id));
                TryShowCharacterSelect();
                break;

            case Opcode.ServerName:
                Server = ServerMessages.ReadServerName(m);
                Character.LevelsGoOn = Servers.DreamWeave.Is(Host, Server.Name);
                _log.Info($"Server: {Server.Name} ({Server.Online} online)");
                break;

            case Opcode.DddInterrogation:
                Net.Send(ClientMessages.DddInterrogationResponse());
                break;

            case Opcode.DddEndDdd:
                _datCheckDone = true;
                TryShowCharacterSelect();
                break;

            case Opcode.DddBeginDdd:
                _log.Info("The server wants to patch DAT files; this client does not take patches yet.");
                break;

            case Opcode.CharacterEnterWorldServerReady when _pendingCharacterId is { } id:
                Net.Send(ClientMessages.CharacterEnterWorld(id, Characters?.Account ?? Account));
                break;

            case Opcode.PlayerCreate:
                PlayerGuid = ServerMessages.ReadGuid(m);
                Social.PlayerGuid = PlayerGuid.Value;
                Inventory.PlayerGuid = PlayerGuid.Value;
                // The server keeps the character in portal space until the client reports it has
                // finished loading. We have nothing to load yet, so report it straight away.
                Net.Send(ClientMessages.LoginComplete(NextAction()));
                // ACE only pushes the allegiance when it changes; ask for it now, as the retail client does.
                RequestAllegiance();
                SetStage(ClientStage.InWorld);
                _inWorld?.TrySetResult(PlayerGuid.Value);
                break;

            case Opcode.ObjectCreate:
                OnObjectCreate(m);
                break;

            case Opcode.UpdateObject:
                OnUpdateObject(m);
                break;

            case Opcode.PublicUpdatePropertyString:
            {
                var (guid, property, value) = WorldMessages.ReadPublicUpdatePropertyString(m);
                if (property != WorldMessages.PropertyStringName || !_objects.TryGetValue(guid, out var renamed)) break;
                renamed.Name = value;
                Redescribed(renamed);
                break;
            }

            case Opcode.UpdatePosition:
            {
                var (guid, position, velocity) = WorldMessages.ReadUpdatePositionAndVelocity(m);
                if (!TakePositionSequences(m, guid))
                {
                    _log.Debug($"ignored an out-of-date position of {guid:X8}");
                    break;
                }
                if (_objects.TryGetValue(guid, out var moved))
                {
                    moved.Position = position;
                    moved.Velocity = velocity;
                    ObjectMoved?.Invoke(moved);
                }
                if (guid == PlayerGuid && _teleporting)
                {
                    // Landed: tell the server we have left portal space, as after login.
                    _teleporting = false;
                    TeleportEndedAt = Math.Max(1, Environment.TickCount64);
                    Net.Send(ClientMessages.LoginComplete(NextAction()));
                    PlayerTeleportEnded?.Invoke(position);
                }
                break;
            }

            case Opcode.PrivateUpdatePosition:
            {
                var r = m.Reader();
                r.ReadByte(); // sequence
                if (WorldMessages.ReadKeptPosition(ref r) is (WorldMessages.LastOutsideDeath, var at)) LastOutsideDeath = at;
                break;
            }

            case Opcode.UpdateMotion:
                OnUpdateMotion(m);
                break;

            case Opcode.VectorUpdate:
            {
                var (guid, velocity, omega, _) = MovementMessages.ReadVectorUpdate(m);
                if (Objects.TryGetValue(guid, out var spun)) spun.Omega = omega;
                ObjectVectorChanged?.Invoke(guid, velocity, omega);
                break;
            }

            case Opcode.Sound:
            {
                var r = m.Reader(); // guid, sound type, volume
                uint guid = r.ReadUInt32(), sound = r.ReadUInt32();
                SoundPlayed?.Invoke(guid, sound, r.ReadSingle());
                break;
            }

            case Opcode.PlayerTeleport:
            {
                ushort teleport = MovementMessages.ReadPlayerTeleport(m);
                if (PlayerGuid is { } player)
                    UpdateSequences(player, s => s with { Teleport = teleport });
                if (!_teleporting)
                    TeleportPortalName = Environment.TickCount64 - Interlocked.Read(ref _lastUsedAt) < 30_000
                        && _objects.GetValueOrDefault(_lastUsed) is { } portal && (portal.Type & World.ItemType.Portal) != 0 ? portal.Name : "";
                _teleporting = true;
                PlayerTeleportStarted?.Invoke();
                break;
            }

            case Opcode.SetState:
            {
                var (guid, state, _, _) = WorldMessages.ReadSetState(m);
                if (!_objects.TryGetValue(guid, out var changed)) break;
                changed.PhysicsState = state;
                ObjectStateChanged?.Invoke(changed);
                break;
            }

            case Opcode.PublicUpdatePropertyBool:
            {
                var (guid, property, value) = WorldMessages.ReadPublicUpdatePropertyBool(m);
                if (property != World.Interaction.Interactions.PropertyLocked || !_objects.TryGetValue(guid, out var locked)) break;
                locked.IsLocked = value;
                ObjectStateChanged?.Invoke(locked);
                break;
            }

            case Opcode.PlayScriptId:
            {
                var (guid, script) = WorldMessages.ReadPlayScriptId(m);
                ScriptPlayed?.Invoke(guid, script);
                break;
            }

            case Opcode.PlayEffect:
            {
                var (guid, type, intensity) = WorldMessages.ReadPlayEffect(m);
                EffectPlayed?.Invoke(guid, type, intensity);
                break;
            }

            case Opcode.ObjDescEvent:
            {
                var (guid, desc) = WorldMessages.ReadObjDescEvent(m);
                if (_objects.TryGetValue(guid, out var dressed)) dressed.Appearance = desc;
                ObjectAppearanceChanged?.Invoke(guid, desc);
                break;
            }
            case Opcode.ParentEvent:
            {
                var (parent, child, location, placement) = WorldMessages.ReadParentEvent(m);
                if (!_objects.TryGetValue(child, out var held)) break;
                held.WielderId = parent;
                held.ContainerId = 0;
                held.ParentLocation = location;
                held.PlacementId = placement;
                held.Position = null;
                ObjectHeldChanged?.Invoke(held);
                break;
            }

            case Opcode.PickupEvent:
            {
                uint guid = WorldMessages.ReadPickupEvent(m);
                if (!_objects.TryGetValue(guid, out var taken)) break;
                taken.ParentLocation = 0;
                taken.Position = null;
                ObjectHeldChanged?.Invoke(taken);
                break;
            }

            case Opcode.ObjectDelete:
            {
                uint guid = WorldMessages.ReadObjectDelete(m);
                _motions.TryRemove(guid, out _);
                _movementSequences.Remove(guid);
                lock (_sequenceLock) { _sequences.Remove(guid); _positionSequences.Remove(guid); }
                if (_objects.TryRemove(guid, out _)) ObjectRemoved?.Invoke(guid);
                Inventory.Remove(guid);
                break;
            }

            case Opcode.InventoryRemoveObject:
            case Opcode.SetStackSize:
            case Opcode.PublicUpdatePropertyInt:
            case Opcode.PublicUpdateInstanceId:
                OnInventoryMessage(m);
                break;

            case Opcode.PrivateUpdateVital:
            {
                var (index, ranks, current) = WorldMessages.ReadUpdateVital(m);
                if (index < 0) break;
                Sheet.VitalRanks[index] = ranks;
                Sheet.VitalCurrent[index] = current;
                SheetChanged?.Invoke(Sheet);
                break;
            }

            case Opcode.PrivateUpdateVitalCurrent:
            {
                var (index, current) = WorldMessages.ReadUpdateVitalCurrent(m);
                if (index < 0) break;
                Sheet.VitalCurrent[index] = current;
                SheetChanged?.Invoke(Sheet);
                break;
            }

            case Opcode.CharacterDelete:
                break; // accepted; the new character list says it is done

            // Restoring is answered with the same message as creating.
            case CharacterCreation.ResponseOpcode when _restoring is { } restored:
            {
                var response = CharacterCreation.ReadResponse(m);
                if (response.Ok && Characters is { } list)
                    Characters = CharacterDeletion.AfterRestore(list, response);
                restored.Done.TrySetResult(CharacterDeletion.RestoreAnswer(response));
                break;
            }

            case CharacterCreation.ResponseOpcode:
            {
                var response = CharacterCreation.ReadResponse(m);
                if (response.Ok && Characters is { } list)
                    Characters = list with { Characters = list.Characters.Append(new CharacterEntry(response.Guid, response.Name, 0)).ToArray() };
                _log.Info(response.Describe());
                _creating?.TrySetResult(response);
                break;
            }

            case Opcode.CharacterError when (_deleting ?? _restoring) is { } change:
                change.Done.TrySetResult(CharacterDeletion.Refused(ServerMessages.ReadCharacterError(m), restoring: _restoring is not null));
                break;

            case Opcode.CharacterError when _creating is { Task.IsCompleted: false } creating:
                creating.TrySetResult(new CharacterCreateResponse(CharacterCreateResult.Undefined, 0, "") { Error = ServerMessages.ReadCharacterError(m) });
                break;

            case Opcode.CharacterError:
                Fail(ServerMessages.DescribeCharacterError(ServerMessages.ReadCharacterError(m)));
                break;

            case Opcode.AccountBoot:
                Fail($"booted {ServerMessages.ReadBootReason(m)}");
                break;

            case Opcode.AccountBanned:
                Fail("this account is banned");
                break;

            case Opcode.HearSpeech:
            case Opcode.HearRangedSpeech:
                Chat?.Invoke(ServerMessages.ReadHearSpeech(m, m.Opcode == Opcode.HearRangedSpeech));
                break;

            case Opcode.ServerMessage:
            {
                var line = ServerMessages.ReadServerMessage(m);
                _serverLineAt = Environment.TickCount64;
                NoteUseFeedback(line.Text);
                Chat?.Invoke(line);
                break;
            }

            case Opcode.GameEvent:
                OnGameEvent(m);
                break;

            default:
                if (Social.TryHandle(m, out var socialLine)) { if (socialLine is not null) Chat?.Invoke(socialLine); break; }
                UnhandledMessage?.Invoke(m);
                break;
        }
    }

    private void OnGameEvent(GameMessage m)
    {
        var r = m.Reader();
        var header = GameEventHeader.Read(ref r);
        if (Contracts.Apply((uint)header.Type, ref r, DateTimeOffset.Now)) return;
        switch (header.Type)
        {
            case GameEventType.ChannelBroadcast:
            {
                uint channel = r.ReadUInt32();
                string sender = r.ReadString16L();
                string text = r.ReadString16L();
                Chat?.Invoke(new ChatLine(ChatMessageType.Channel, sender == "" ? "You" : sender, text, ChannelName(channel)));
                break;
            }
            case GameEventType.Tell:
            {
                string text = r.ReadString16L();
                string sender = r.ReadString16L();
                uint? from = r.Remaining >= 4 ? r.ReadUInt32() : null; // then the target and chat type
                Chat?.Invoke(new ChatLine(ChatMessageType.Tell, sender, text, "Tell", SenderGuid: from) { ToSelf = from is { } g && g != 0 && g == PlayerGuid });
                break;
            }
            case GameEventType.HouseUpdateRestrictions:
                if (World.Housing.HouseRestrictions.ReadUpdate(ref r) is { } update && _objects.TryGetValue(update.House, out var house))
                    house.Details.HouseRestrictions = update.Restrictions;
                break;
            case GameEventType.QueryItemManaResponse:
            {
                uint item = r.ReadUInt32();
                float mana = r.ReadSingle();
                ItemManaUpdated?.Invoke(item, r.ReadUInt32() != 0 ? Math.Clamp(mana, 0, 1) : null);
                break;
            }
            case GameEventType.PopupString:
            case GameEventType.CommunicationTransientString:
            {
                string text = r.ReadString16L();
                NoteUseFeedback(text);
                if (header.Type == GameEventType.PopupString && text.Trim() != "") Popups.Enqueue(text);
                Chat?.Invoke(new ChatLine(ChatMessageType.System, "", text));
                break;
            }
            case GameEventType.UseDone:
            {
                uint error = r.ReadUInt32();
                // A craft the server has just explained in its own words ("... because the sigil is
                // already visible") needs no general "you do not pass the requirements" after it.
                bool explained = error is >= 0x0435 and <= 0x0439 && Environment.TickCount64 - _serverLineAt < 1500;
                if (!explained && !World.Interaction.WeenieErrors.IsSilent(error) && World.Interaction.WeenieErrors.Describe(error) is { } message)
                {
                    if (error == 0x0400 && _lastCast is var refused and not 0) message = ComponentRefusal?.Invoke(refused) ?? message;
                    Chat?.Invoke(new ChatLine(ChatMessageType.System, "", message));
                }
                UseDone?.Invoke(error);
                break;
            }
            case GameEventType.PlayerDescription:
                WorldMessages.ReadPlayerDescription(ref r, Sheet);
                SheetChanged?.Invoke(Sheet);
                ReadSpellbook(m);
                if (World.Inventory.InventoryMessages.ReadPlayerDescriptionInventory(m.Payload) is { } carried)
                    Inventory.Load(carried);
                break;
            case GameEventType.ViewContents:
            case GameEventType.InventoryPutObjInContainer:
            case GameEventType.WieldObject:
            case GameEventType.InventoryPutObjectIn3D:
            case GameEventType.CloseGroundContainer:
            case GameEventType.InventoryServerSaveFailed:
                OnInventoryEvent(header.Type, ref r);
                break;
            case GameEventType.ApproachVendor:
            {
                var vendor = World.Inventory.VendorInfo.Read(ref r);
                Vendor = vendor;
                VendorOpened?.Invoke(vendor);
                break;
            }
            case GameEventType.IdentifyObjectResponse:
            {
                var appraisal = World.Appraisal.ItemAppraisal.Read(ref r);
                Appraisals[appraisal.Guid] = appraisal;
                Appraised?.Invoke(appraisal);
                break;
            }
            case GameEventType.UpdateHealth:
            {
                uint guid = r.ReadUInt32();
                HealthUpdated?.Invoke(guid, r.ReadSingle());
                break;
            }
            case GameEventType.WeenieError:
            {
                uint code = r.ReadUInt32();
                bool explained = code is >= 0x0435 and <= 0x0439 && Environment.TickCount64 - _serverLineAt < 1500;
                if (!World.Interaction.WeenieErrors.IsSilent(code) && !explained) Chat?.Invoke(new ChatLine(ChatMessageType.System, "", DescribeWeenieError(code)));
                break;
            }
            case GameEventType.WeenieErrorWithString:
            {
                // An error the server words itself ("You fail to affect X because ..."): code, then the text.
                uint code = r.ReadUInt32();
                string text = r.ReadString16L();
                Chat?.Invoke(new ChatLine(ChatMessageType.System, "", World.Interaction.WeenieErrors.Describe(code, text) ?? (text != "" ? text : DescribeWeenieError(code))));
                break;
            }
            case GameEventType.AttackDone:
            case GameEventType.CombatCommenceAttack:
            case GameEventType.AttackerNotification:
            case GameEventType.DefenderNotification:
            case GameEventType.EvasionAttackerNotification:
            case GameEventType.EvasionDefenderNotification:
            case GameEventType.VictimNotification:
            case GameEventType.KillerNotification:
            case GameEventType.MagicUpdateSpell:
            case GameEventType.MagicRemoveSpell:
                OnCombatEvent(header.Type, ref r);
                break;
            case GameEventType.MagicUpdateEnchantment:
            case GameEventType.MagicRemoveEnchantment:
            case GameEventType.MagicUpdateMultipleEnchantments:
            case GameEventType.MagicRemoveMultipleEnchantments:
            case GameEventType.MagicPurgeEnchantments:
            case GameEventType.MagicDispelEnchantment:
            case GameEventType.MagicDispelMultipleEnchantments:
            case GameEventType.MagicPurgeBadEnchantments:
                try
                {
                    if (Enchantments.TryHandle((uint)header.Type, ref r)) EnchantmentsChanged?.Invoke();
                }
                catch (EndOfStreamException ex)
                {
                    _log.Debug($"could not read {header.Type}: {ex.Message}");
                }
                break;
            default:
                if (Social.TryHandle(m, out var socialLine)) { if (socialLine is not null) Chat?.Invoke(socialLine); break; }
                // Questions are tracked here and still passed on: the automations read them too.
                if ((uint)header.Type == World.Interaction.ServerQuestions.RequestEvent)
                {
                    try
                    {
                        var q = World.Interaction.ServerQuestions.Read(ref r);
                        if (q.Kind == World.Interaction.QuestionKind.Craft) q = q with { Tool = _lastUseSource, Target = _lastUnlockTarget };
                        Questions.Ask(q);
                    }
                    catch (EndOfStreamException) { }
                }
                else if ((uint)header.Type == World.Interaction.ServerQuestions.DoneEvent && r.Remaining >= 8)
                {
                    uint kind = r.ReadUInt32();
                    Questions.Close(kind, r.ReadUInt32());
                }
                UnhandledMessage?.Invoke(m);
                break;
        }
    }

    /// <summary>Combat and spell book events: chat lines, attack state, learned spells.</summary>
    private void OnCombatEvent(GameEventType type, ref PacketReader r)
    {
        switch (type)
        {
            case GameEventType.AttackDone:
                AttackDone?.Invoke(r.Remaining >= 4 ? r.ReadUInt32() : 0);
                break;
            case GameEventType.CombatCommenceAttack:
                AttackCommenced?.Invoke();
                break;
            case GameEventType.MagicUpdateSpell:
                if (Spellbook.Learn(World.Combat.CombatMessages.ReadSpellId(ref r))) SpellbookChanged?.Invoke();
                break;
            case GameEventType.MagicRemoveSpell:
                if (Spellbook.Forget(World.Combat.CombatMessages.ReadSpellId(ref r))) SpellbookChanged?.Invoke();
                break;
            default:
                if (World.Combat.CombatMessages.ReadNotice(type, ref r) is not { } notice) break;
                CombatNotice?.Invoke(notice);
                Chat?.Invoke(notice.ToChatLine());
                break;
        }
    }

    /// <summary>Reads the spell book and spell bars from a PlayerDescription (a second pass over the whole event).</summary>
    private void ReadSpellbook(GameMessage m)
    {
        try
        {
            var r = m.Reader();
            GameEventHeader.Read(ref r);
            var snapshot = World.Combat.PlayerDescriptionSpells.Read(ref r);
            Spellbook.Reset(snapshot.Known, snapshot.Bars);
            SpellbookChanged?.Invoke();
            CharacterOptions1 = snapshot.CharacterOptions1;
            CharacterOptions2 = snapshot.CharacterOptions2;
            CharacterOptionsChanged?.Invoke();
            LastOutsideDeath = snapshot.LastOutsideDeath;
            Shortcuts.Reset(snapshot.Shortcuts);
            Components.Reset(snapshot.DesiredComponents);
            Enchantments.Reset(snapshot.Enchantments);
            EnchantmentsChanged?.Invoke();
        }
        catch (EndOfStreamException ex)
        {
            _log.Debug($"could not read the spell book: {ex.Message}");
        }
    }

    private void OnObjectCreate(GameMessage m)
    {
        WorldObject obj;
        try
        {
            obj = WorldMessages.ReadObjectCreate(m);
        }
        catch (EndOfStreamException ex)
        {
            _log.Debug($"could not read {m}: {ex.Message}");
            return;
        }
        _objects[obj.Guid] = obj;
        if (obj.Guid == PlayerGuid && string.IsNullOrEmpty(Sheet.Name)) Sheet.Name = obj.Name;
        Inventory.OnObjectCreated(obj);

        MotionState? motion = null;
        lock (_sequenceLock) _positionSequences.Remove(obj.Guid);
        try
        {
            var (initial, sequences) = MovementMessages.ReadObjectCreatePhysics(m);
            lock (_sequenceLock) { _sequences[obj.Guid] = sequences; _positionSequences[obj.Guid] = null; }
            motion = initial;
        }
        catch (EndOfStreamException ex)
        {
            _log.Debug($"could not read the physics timestamps of {obj}: {ex.Message}");
        }
        _movementSequences.Remove(obj.Guid);
        _motions[obj.Guid] = motion ?? MotionState.Idle;

        ObjectAdded?.Invoke(obj);
        ObjectMotionChanged?.Invoke(obj.Guid, _motions[obj.Guid]);
    }

    /// <summary>
    /// UpdateObject: a known object described anew. It is updated in place, so an item keeps its
    /// slot in the pack and a being in the world isn't drawn afresh.
    /// </summary>
    private void OnUpdateObject(GameMessage m)
    {
        WorldObject newer;
        try
        {
            newer = WorldMessages.ReadObjectCreate(m);
        }
        catch (EndOfStreamException ex)
        {
            _log.Debug($"could not read {m}: {ex.Message}");
            return;
        }
        if (!_objects.TryGetValue(newer.Guid, out var known)) { OnObjectCreate(m); return; }
        known.Redescribe(newer);
        if (known.IsInWorld || known.IsHeldInHand) ObjectAppearanceChanged?.Invoke(known.Guid, known.Appearance);
        Redescribed(known);
    }

    private void Redescribed(WorldObject obj)
    {
        // What an earlier look at an item said may no longer hold.
        if (!obj.IsCreature && !obj.IsPlayer) Appraisals.Remove(obj.Guid, out _);
        Inventory.NotifyDescribed(obj.Guid);
        ObjectStateChanged?.Invoke(obj);
    }

    private void OnUpdateMotion(GameMessage m)
    {
        MotionUpdate update;
        try
        {
            update = MovementMessages.ReadUpdateMotion(m);
        }
        catch (EndOfStreamException ex)
        {
            _log.Debug($"could not read {m}: {ex.Message}");
            return;
        }

        // Motion messages can arrive out of order; keep only the newest.
        if (_movementSequences.TryGetValue(update.Guid, out var last) && !MotionSequences.IsNewer(update.MovementSequence, last))
            return;
        _movementSequences[update.Guid] = update.MovementSequence;

        UpdateSequences(update.Guid, s => s with { Instance = update.InstanceSequence, ServerControl = update.ServerControlSequence });
        _motions[update.Guid] = update.State;
        ObjectMotionChanged?.Invoke(update.Guid, update.State);
        if (update.Target is not null && update.Type is MovementType.MoveToObject or MovementType.MoveToPosition
                or MovementType.TurnToObject or MovementType.TurnToHeading
                // An attack that keeps its attacker at arm's length of its foe; our own character goes where the player steers.
                || update.Target is { TargetGuid: not 0 } && update.Type == MovementType.General && update.Guid != PlayerGuid)
            ObjectMoveToOrdered?.Invoke(update.Guid, update.Type, update.Target.Value);
    }

    /// <summary>
    /// Text for a WeenieError. Some codes are notices rather than errors (ACE sends
    /// TurbineChatIsEnabled at every login); unknown ones show their number.
    /// </summary>
    private static string DescribeWeenieError(uint code) => code switch
    {
        0x051D => "Turbine Chat is enabled.",
        _ when World.Interaction.WeenieErrors.Describe(code) is { } known => known,
        _ => $"(error 0x{code:X4})",
    };

    /// <summary>
    /// Notes an UpdatePosition's timestamps. False when it is older than what we know: from before
    /// a teleport or a forced move, or overtaken by a later update.
    /// </summary>
    private bool TakePositionSequences(GameMessage m, uint guid)
    {
        try
        {
            var (instance, position, teleport, forcePosition) = MovementMessages.ReadUpdatePositionSequences(m);
            lock (_sequenceLock)
            {
                var known = _sequences.GetValueOrDefault(guid);
                if (_positionSequences.TryGetValue(guid, out var last))
                {
                    if (MotionSequences.IsNewer(known.Instance, instance)) return false;
                    // A new instance of the object starts its other numbers afresh.
                    if (instance == known.Instance
                        && (MotionSequences.IsNewer(known.Teleport, teleport)
                            || MotionSequences.IsNewer(known.ForcePosition, forcePosition)
                            || (last is { } l && MotionSequences.IsNewer(l, position)))) return false;
                }
                _positionSequences[guid] = position;
                _sequences[guid] = known with { Instance = instance, Teleport = teleport, ForcePosition = forcePosition };
            }
        }
        catch (EndOfStreamException)
        {
            // An UpdatePosition without its trailing timestamps: keep the ones we have.
        }
        return true;
    }

    private void UpdateSequences(uint guid, Func<MotionSequences, MotionSequences> change)
    {
        lock (_sequenceLock)
            _sequences[guid] = change(_sequences.TryGetValue(guid, out var s) ? s : default);
    }

    private void TryShowCharacterSelect()
    {
        if (Characters is null || !_datCheckDone || Stage != ClientStage.Connecting) return;
        SetStage(ClientStage.CharacterSelect);
        _characterListReady?.TrySetResult(Characters);
    }

    private void Fail(string reason)
    {
        _log.Error(reason);
        var error = new InvalidOperationException(reason);
        _characterListReady?.TrySetException(error);
        _inWorld?.TrySetException(error);
    }

    private void OnDisconnected(string reason)
    {
        SetStage(ClientStage.Disconnected);
        var error = new IOException(reason);
        _characterListReady?.TrySetException(error);
        _inWorld?.TrySetException(error);
        _deleting?.Done.TrySetException(error);
        _restoring?.Done.TrySetException(error);
        Disconnected?.Invoke(reason);
    }

    private void SetStage(ClientStage stage)
    {
        if (Stage == stage) return;
        Stage = stage;
        StageChanged?.Invoke(stage);
    }

    private static string ChannelName(uint channel) => channel switch
    {
        0x00000800 => "Fellowship",
        0x00001000 => "Vassals",
        0x00002000 => "Patron",
        0x00004000 => "Monarch",
        0x01000000 => "Co-Vassals",
        0x02000000 => "Allegiance",
        _ => $"Channel 0x{channel:X}",
    };

    private static async Task<IPAddress> ResolveAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new IOException($"Could not resolve {host}.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_net is null) return;
        Disconnect();
        await _net.DisposeAsync();
        _net = null;
    }
}
