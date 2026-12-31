using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using Godot;
using Virindi.Audio;
using Virindi.Effects;
using Virindi.Ui;
using Virindi.Ui.Combat;
using Virindi.Ui.Hud;
using Virindi.Ui.Options;

namespace Virindi.World;

/// <summary>
/// The in-game screen: sky, light, streamed terrain, a marker per object, the orbit camera and
/// the HUD. It listens to <see cref="GameClient"/> (events are marshalled to the main thread by
/// <see cref="Main.Post"/>) and keeps the scene in step with what the server reports.
/// </summary>
public partial class WorldScreen : Node3D
{
    private const float PickRadiusPixels = 40f;

    private readonly Main _main;
    private readonly GameClient _client;
    private readonly Dictionary<uint, ObjectMarker> _markers = new();
    private Node3D _objectRoot = null!;
    private Terrain _terrain = null!;
    private OrbitCamera _camera = null!;
    private PlayerController _player = null!;
    private Virindi.Ui.Quests.QuestJournal _quests = null!;
    private Virindi.Automation.BotDriver _lifeTank = null!;
    private Virindi.Plugins.PluginDriver _plugins = null!;
    private MotionState _ownMotion = MotionState.Idle;
    private uint? _targetGuid;
    private Hud _hud = null!;
    private BugReporter _bugs = null!;
    private Virindi.Ui.Character.CharacterWindow? _characterWindow;
    private PortalSpace _portal = null!;
    private EscapeMenu _menu = null!;
    private Virindi.Ui.Chess.ChessUi? _chess;
    private CombatController _combat = null!;
    private Virindi.Ui.Inventory.InventoryUi _inventory = null!;
    private TargetIndicator _targetRing = null!;
    private AudioManager _audio = null!;
    private EffectResources _effects = null!;
    private bool _placed;
    private double _minimapTimer;
    private double _ambienceTimer;
    private uint? _lastClickGuid;
    private ulong _lastClickTime;

    public WorldScreen(Main main)
    {
        _main = main;
        _client = main.Client ?? throw new InvalidOperationException("Not logged in.");
        Name = "World";
    }

    // Yield at safe boundaries on the main thread. The caller groups cheap stages into one frame.
    internal IEnumerable<string> Open()
    {
        string character = _client.Characters?.Characters.FirstOrDefault(c => c.Id == _client.PlayerGuid)?.Name ?? _client.Sheet.Name;
        if (character != "") WindowPlaces.Begin(_client.Server?.Name ?? "", character);
        var overlay = CreateOverlay();
        AddChild(overlay);
        yield return "- portal and menu";
        AddChild(CreateEnvironment());

        _terrain = new Terrain(_main.Dats!, _main.Models!, _main.GroundTextures, _main.Cells) { Radius = GameSettings.Current.ViewDistance };
        AddChild(_terrain);
        GameSettings.Changed += OnSettingChanged;
        if (_terrain.FixedEffects is { } lasting) lasting.Indoors = () => _player?.PredictedPosition is { IsIndoors: true };
        AddChild(_objectRoot = new Node3D { Name = "Objects" });
        AddChild(_targetRing = new TargetIndicator());
        _camera = new OrbitCamera
        {
            UseSettings = true,
            Subject = () => _client.PlayerGuid is { } self && _markers.TryGetValue(self, out var own) ? own : null,
        };
        AddChild(_camera);

        yield return "- environment";
        _quests = new Virindi.Ui.Quests.QuestJournal(_client);
        _quests.QuestListArrived += shown =>
        {
            var notice = new ChatLine(ChatMessageType.System, "", Virindi.Ui.Quests.QuestJournal.UbNotice);
            if (shown) _hud.OnChat(notice);
            else _plugins.Hides(notice);
        };
        if (_main.Dats is { } files) _quests.ContractInfos = files.Contracts;
        AddChild(_quests);
        yield return "- quests";
        // LifeTank, the macro: its engine runs here, its window lives in the HUD (K).
        _lifeTank = new Virindi.Automation.BotDriver(_client, _main, null,
            text => _main.Post(this, () => _hud.OnChat(new ChatLine(ChatMessageType.System, "", "[LifeTank] " + text))));
        AddChild(_lifeTank);
        yield return "- LifeTank setup";
        // Mag-Tools' "/mt select", "/mt get xy" and "/mt quit" reach the world screen through these.
        _lifeTank.Host.MagSelectedProvider = () => _inventory?.Context.Picked is { } item and not 0 && _client.Objects.ContainsKey(item) ? item : _targetGuid;
        _lifeTank.Host.SightTest = InSight;
        _lifeTank.Host.MagSelectHandler = guid =>
        {
            if (!_client.Objects.TryGetValue(guid, out var picked)) return false;
            SetTarget(picked);
            return true;
        };
        _lifeTank.Host.MagCursorProvider = () => GetViewport().GetMousePosition() is var m ? ((int)m.X, (int)m.Y) : null;
        _lifeTank.Host.MagQuitHandler = () => GetTree().Quit(); // as the game menu's Quit does
        _hud = new Hud(_client) { Journal = _quests, LifeTank = _lifeTank };
        _hud.LogoutRequested += LogOutToCharacterSelect;
        _hud.Staged = true;
        AddChild(_hud);
        foreach (string stage in _hud.Build()) yield return stage;
        yield return "- HUD finalization";
        // RynthSuite plugins: they share LifeTank's way into the game, see chat as it is shown, and may take typed lines.
        _plugins = new Virindi.Plugins.PluginDriver(_client, _main, _lifeTank.Host, () => _lifeTank.Engine.Running)
        {
            Staged = true,
            Display = _hud.OnChat,
            Command = text => { if (_hud.Chat.Command?.Invoke(text) != true) _hud.Chat.Commands.TryHandle(text); },
        };
        var hidden = _hud.HideChatLine;
        _hud.HideChatLine = line => hidden?.Invoke(line) == true | _plugins.Hides(line);
        _hud.Chat.Typed = text =>
        {
            _quests.Stamps.PlayerTyped(text, DateTimeOffset.Now); // "/myquests" typed: show its answer
            return _plugins.TakesTyped(text);
        };
        _plugins.UiBlocked = () => _menu.IsOpen || _portal.IsActive || !_hud.Visible;
        // RynthAi's World button opens Virindi's own world map.
        RynthCore.Engine.RynthUi.WorldMapShown = () => _hud.WorldMapShown;
        RynthCore.Engine.RynthUi.ToggleWorldMap = _hud.ToggleWorldMap;
        _hud.MapNavigate = _plugins.AskNav;
        _hud.TypingElsewhere = () => _plugins.Typing;
        _hud.ChatReplaced = () => _plugins.ReplacesChat;
        AddChild(_plugins);
        yield return "- plugin setup";
        foreach (string stage in _plugins.LoadStages()) yield return stage;
        var marks = new Virindi.Plugins.PluginView(() => _lifeTank.Host.NavPosition);
        AddChild(marks);
        _plugins.View = marks;
        yield return "- plugin view";
        _combat = new CombatController(_client, () => _targetGuid, _hud, _main.Dats);
        _combat.AutoTarget = AutoTarget;
        AddChild(_combat);
        yield return "- combat";
        // What meta expressions read and do beyond the network model: the selection, quests, skills.
        var host = _lifeTank.Host;
        host.ExprSelection = () => _targetGuid;
        host.ExprSelector = guid => SetTarget(host.Find(guid));
        host.ExprQuests = _quests.Log;
        _quests.Changed += () => host.ExprQuests = _quests.Log;
        host.ExprChatPaster = text => _hud.Chat.Paste(text);
        if (_main.Dats?.Portal is { } portalDat)
        {
            host.ExprComponents = AcClient.Core.Dat.Spells.SpellComponents.Load(portalDat).DistinctBy(c => c.Id).ToDictionary(c => c.Id);
            AcClient.Core.Automation.VTank.Loot.VTankColors.Palettes = PaletteColors(portalDat);
        }
        try { if (_main.Dats?.Portal is { } portal) host.ExprSkills = AcClient.Core.World.Character.SkillTable.Load(portal)?.Skills; }
        catch (Exception e) { GD.PushWarning($"Skill table not loaded for meta expressions: {e.Message}"); }
        yield return "- meta data";
        Interaction();
        MoveChild(overlay, -1); // Keep Escape ahead of HUD input, as before staged loading.
        yield return "- interactions";
        AddChild(Virindi.Ui.Character.CharacterWindowLayer.For(_client, _main.Dats, () => _hud.IsTypingChat));
        yield return "- character window";
        var inventory = Virindi.Ui.Inventory.InventoryUi.ForClient(_client, _main.Dats, _hud.Bags, () => _hud.IsTypingChat || _menu.IsOpen);
        AddChild(inventory);
        var quickBar = new Virindi.Ui.Inventory.QuickBar(inventory.Context, _client.Shortcuts,
            (index, item) => { try { _client.SetShortcut(index, item); } catch (Exception) { /* not connected */ } },
            index => { try { _client.ClearShortcut(index); } catch (Exception) { /* not connected */ } })
        {
            IsTyping = () => _hud.IsTypingChat || _menu.IsOpen,
            SpellBarVisible = () => _hud.ActionBar.Visible,
            OpenMainPack = () => { if (_client.PlayerGuid is { } me) inventory.Backpack.Open(me); },
        };
        _hud.QuickBarHost?.AddChild(quickBar);
        _plugins.Shortcut = (what, slot, item) =>
        {
            if (what == 0) { quickBar.Use(slot); return; }
            try { if (what == 1) _client.SetShortcut(slot, item); else _client.ClearShortcut(slot); } catch (Exception) { /* not connected */ }
        };
        _plugins.Panel = PluginPanel;
        _inventory = inventory;
        var selected = new Virindi.Ui.Inventory.SelectedItemFrame(inventory.Context) {
            AskMana = item => { try { _client.QueryItemMana(item); } catch (InvalidOperationException) { /* not connected */ } },
        };
        _hud.AddSelectedItem(selected);
        void ManaKnown(uint item, float? full) => _main.Post(this, () => selected.SetMana(item, full));
        _client.ItemManaUpdated += ManaKnown;
        TreeExiting += () => _client.ItemManaUpdated -= ManaKnown;
        // Kits, mana stones and salvage picked up to use on a target: say so, and show a crosshair cursor
        // Dropping an item on someone hands it to them.
        inventory.Context.WorldTarget = () => Pick(GetViewport().GetMousePosition());
        inventory.Context.Notice = text => _hud.Alert(text, AcClient.Core.World.Combat.AlertSeverity.Notice);
        inventory.Context.ArmedChanged += armed => Input.SetDefaultCursorShape(armed is null ? Input.CursorShape.Arrow : Input.CursorShape.Cross);
        // ...and the item itself at the mouse, in a ring, above every window.
        var armedLayer = new CanvasLayer { Layer = 120 };
        armedLayer.AddChild(new Virindi.Ui.Inventory.ArmedCursor(inventory.Context));
        AddChild(armedLayer);
        inventory.Context.Say = text => _hud.OnChat(new AcClient.Core.Messages.ChatLine(AcClient.Core.Messages.ChatMessageType.Salvaging, "", text));
        yield return "- inventory setup";
        AddChild(Virindi.Ui.Books.BookUi.ForClient(_client));
        var barber = Virindi.Ui.Barber.BarberUi.ForClient(_client, _main);
        barber.Say = text => _hud.OnChat(new AcClient.Core.Messages.ChatLine(AcClient.Core.Messages.ChatMessageType.System, "", text));
        AddChild(barber);
        var chess = _chess = Virindi.Ui.Chess.ChessUi.ForClient(_client, _main);
        chess.Say = barber.Say;
        AddChild(chess);
        _menu.Chess = chess.Open;
        // The corner window buttons call the windows directly (they listen for real key presses).
        _hud.Menu.Handlers[GameAction.OpenInventory] = inventory.ToggleBackpack;
        _hud.Menu.Handlers[GameAction.OpenSpellbook] = _combat.ToggleSpellbook;
        _hud.Menu.Handlers[GameAction.OpenFriends] = _hud.Social.Toggle;
        yield return "- books and barber";
        var housing = Virindi.Ui.Housing.HousingUi.ForClient(_client, () => _hud.IsTypingChat || _menu.IsOpen);
        housing.Where = () => _player.PredictedPosition is { IsIndoors: false } at ? new System.Numerics.Vector2(at.Global.X, at.Global.Y) : null;
        housing.IndoorCell = cell =>
        {
            if (_main.Dats?.Cell.Read(cell) is not { } data) return null;
            var origin = AcClient.Core.Dat.Cells.EnvCell.Parse(data).Frame.Origin;
            return new System.Numerics.Vector2(origin.X, origin.Y);
        };
        housing.ShowOnMap = _hud.ShowOnMap;
        AddChild(housing);
        _hud.Menu.Handlers[GameAction.OpenHousing] = housing.Toggle;
        _hud.Menu.Handlers[GameAction.OpenOptions] = () => _menu.OpenOptions();
        if (GetChildren().OfType<Virindi.Ui.Character.CharacterWindowLayer>().FirstOrDefault() is { } characterLayer)
        {
            _hud.Menu.Handlers[GameAction.OpenCharacter] = characterLayer.Toggle;
            characterLayer.Window.Buffs = () => (_client.Enchantments, _client.Sheet); // the registry is new at each login
            // RynthOracle's Skills / Attributes / Progress tabs open it at the page.
            RynthCore.Engine.RynthUi.OpenCharacter = tab =>
            {
                var page = tab == 0 ? Virindi.Ui.Character.CharacterWindow.Page.Skills : Virindi.Ui.Character.CharacterWindow.Page.Character;
                if (characterLayer.Window.Visible) characterLayer.Window.ShowPage(page); else characterLayer.Window.Open(page);
            };
            // The Info tab shows the burden too.
            (int, int)? lastBurden = null;
            characterLayer.Window.Burden = () => lastBurden;
            characterLayer.Window.Ribbons = () => inventory.Context.Model.AllCarried().Where(AcClient.Core.World.Character.Society.IsRibbon).Sum(i => Math.Max(1, i.Details.StackSize ?? 1));
            // And the ratings, which the server only adds up when a character is appraised.
            characterLayer.Window.AskRatings = () =>
            {
                if (_client.PlayerGuid is not { } me) return;
                try { _client.Appraise(me); } catch (InvalidOperationException) { /* not connected */ }
            };
            characterLayer.Window.Ratings = () => _client.PlayerGuid is { } me && _client.Appraisals.TryGetValue(me, out var known)
                ? AcClient.Core.World.Appraisal.CreatureSheet.Ratings(known) : null;
            _characterWindow = characterLayer.Window;
            inventory.BurdenChanged += (carried, capacity) => { lastBurden = (carried, capacity); characterLayer.Window.InfoChanged(); };
        }
        yield return "- housing and character data";
        var inspect = _inspect = new Virindi.Ui.Inspect.InspectController(_client, _hud, _main.Dats, inventory.Context.Icons);
        AddChild(inspect);
        // The character sheet holds the equipment, the skills and the spellbook as tabs (C, P, B).
        if (GetChildren().OfType<Virindi.Ui.Character.CharacterWindowLayer>().FirstOrDefault() is { } sheet)
        {
            var window = sheet.Window;
            inventory.Equipment.Models = _main.Models;
            inventory.Equipment.Character = () => _client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var o) ? o : null;
            // Equipment and model, then allegiance and fellowship underneath.
            var equipmentColumn = new VBoxContainer();
            equipmentColumn.AddThemeConstantOverride("separation", 10);
            equipmentColumn.AddChild(inventory.Equipment);
            equipmentColumn.AddChild(new Virindi.Ui.Character.AffiliationView
            {
                Allegiance = () => _client.Social.Allegiance,
                Fellowship = () => _client.Social.Fellowship,
                PassedUp = () => _client.Character.Int64(AcClient.Core.World.Character.CharacterStats.PropPassedUpXp),
            });
            window.AttachEquipment(equipmentColumn, inventory.Equipment.Refresh);
            window.Opened += () => { try { _client.RequestAllegiance(); } catch (Exception) { /* not connected */ } };
            window.AttachVassals(new Virindi.Ui.Character.VassalsView { Allegiance = () => _client.Social.Allegiance });
            var titleNames = _main.Dats?.Titles;
            if (_main.Dats is { } xpDats)
            {
                _hud.XpRules = Virindi.Ui.Character.CharacterData.For(xpDats).Rules;
                _hud.BuffSpells = Virindi.Ui.Combat.SpellData.For(xpDats);
            }
            window.AttachTitles(() => _client.Social.Titles, id => titleNames?.Name(id) ?? $"Title {id}", _client.SetTitle);
            inventory.PaperdollKey = () => window.Open(Virindi.Ui.Character.CharacterWindow.Page.Character);
            _combat.Spellbook.Embed();
            window.AttachSpellbook(_combat.Spellbook);
            _combat.SpellbookKey = () => window.Open(Virindi.Ui.Character.CharacterWindow.Page.Spellbook);
        }
        InspectRequested += guid => inspect.Inspect(guid);
        _hud.SelectSelfRequested += () => { if (_client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var self)) SetTarget(self); };
        _hud.RadarPicked += guid => { if (_client.Objects.TryGetValue(guid, out var marked)) SetTarget(marked); };
        _hud.InspectSelfRequested += () => { if (_client.PlayerGuid is { } me) InspectRequested?.Invoke(me); };
        // A quick right-click (not a camera drag) on anything you can pick (a person, a creature,
        // an item on the ground, a door) targets and inspects it.
        _camera.RightClicked += at =>
        {
            if (_hud.IsTypingChat || _menu.IsOpen || Pick(at, includeSelf: true) is not { } thing) return;
            if (thing.Guid != _client.PlayerGuid) SetTarget(thing); // inspecting yourself leaves your target alone
            InspectRequested?.Invoke(thing.Guid);
        };
        _hud.InspectTargetRequested += () => { if (_targetGuid is { } target) InspectRequested?.Invoke(target); };
        inventory.Context.InspectRequested += (guid, window) => { if (window) inspect.Inspect(guid); else inspect.Summarize(guid); };

        yield return "- inspect and equipment";
        // Sound and effects must exist before any marker is created (markers read them on creation).
        _audio = new AudioManager(new AcClient.Core.Dat.Sound.SoundLibrary(_main.Dats!.Portal), _main.Models!.Library.GetSetup) { PlayerGuid = _client.PlayerGuid };
        _audio.ObjectLookup = guid => _markers.TryGetValue(guid, out var m)
            ? (m, _audio.SoundTableFor(m.Object))
            : (null, _client.Objects.TryGetValue(guid, out var o) ? _audio.SoundTableFor(o) : 0u);
        using (FrameWatch.Time("- sound opening")) AddChild(_audio);
        _effects = EffectResources.For(_main.Dats!, _main.Models!);

        yield return "- audio and effects";
        _player = new PlayerController(_client, _terrain, () => _hud.IsTypingChat || _menu.IsOpen || _portal.IsActive || _client.LoggingOut);
        _hud.JumpBar.Source = () => (_player.JumpCharging, _player.JumpCharge, _player.JumpPrecision, _player.LastJump);
        _player.Moved += OnPredictedMove;
        _player.StoppedByHouse += OnStoppedByHouse;
        AcClient.Core.World.Character.SkillInfo? jumping = null;
        try { if (_main.Dats?.Portal is { } dat) jumping = AcClient.Core.World.Character.SkillTable.Load(dat)?.Get(JumpSkillId); }
        catch (Exception e) { GD.PushWarning($"Skill table not loaded for jumping: {e.Message}"); }
        _player.JumpAbility = () => JumpAbility(jumping);
        _player.AutorunEnds = () => _portal.IsActive || _client.LoggingOut;
        AddChild(_player);
        AddChild(new ServerPopups(() => _client.Popups.TryDequeue(out var text) ? text : null, () => !_portal.IsActive));
        _hud.Chat.Commands.GestureRequested = _player.Gesture;
        _gestures = new Virindi.Ui.Emotes.GestureWheelUi
        {
            Models = _main.Models,
            Character = () => _client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var o) ? o : null,
        };
        _gestures.Chosen += _player.Gesture;
        _player.GestureRefused += why => _hud.Alert(why, AcClient.Core.World.Combat.AlertSeverity.Notice);
        AddChild(_gestures);
        _hud.Fought += () => MusicPlayer.Instance?.Fought();
        _hud.Chat.Commands.FillComponents = () => _inventory.Backpack.Components.Refill();
        _hud.Chat.Commands.LocationText = () => _player.PredictedPosition is { } at
            ? $"0x{at.Cell:X8} [{at.Local.X:F6} {at.Local.Y:F6} {at.Local.Z:F6}] {at.Rotation.W:F6} {at.Rotation.X:F6} {at.Rotation.Y:F6} {at.Rotation.Z:F6} ("
              + AcClient.Core.Automation.Nav.NavGeometry.Coords(at) + ")"
            : null;
        _hud.Chat.Commands.ObjectInfoText = ObjectInfo;
        _bugs = new BugReporter(_client) { Where = _hud.Chat.Commands.LocationText, Target = ObjectInfo, Plugins = _plugins.Describe, LifeTank = _lifeTank };
        _hud.Chat.Commands.BugReport = note => _bugs.Write(note, GetViewport());
        _lifeTank.SetSteering(new Virindi.Automation.PlayerSteering(_player)); // LifeTank moves the character through it

        yield return "- player and gestures";
        _client.ObjectAdded += OnObjectAdded;
        _client.ObjectMoved += OnObjectMoved;
        _client.ObjectRemoved += OnObjectRemoved;
        _client.Chat += OnChat;
        _client.SheetChanged += OnSheetChanged;
        _client.EnchantmentsChanged += OnSpellsChanged;
        _client.ObjectMotionChanged += OnMotionChanged;
        _client.ObjectAppearanceChanged += OnAppearanceChanged;
        _client.ObjectHeldChanged += OnObjectAdded;
        _client.InventoryChanged += OnInventoryChangedForHeld;
        _client.HealthUpdated += OnHealthUpdated;
        _client.SoundPlayed += _audio.OnServerSound;
        EffectLog.Start();
        _client.UnhandledMessage += OnUnhandled;
        _client.ScriptPlayed += OnScriptPlayed;
        _client.EffectPlayed += OnEffectPlayed;
        _client.ObjectMoveToOrdered += OnMoveToOrdered;
        _client.PlayerTeleportStarted += OnTeleportStarted;
        _client.PlayerTeleportEnded += OnTeleportEnded;
        _client.ObjectVectorChanged += OnVectorChanged;
        Virindi.Ui.Map.DungeonNames.UseLearnedFile(ProjectSettings.GlobalizePath("user://dungeon-names.txt"));
        _client.CombatNotice += OnCombatNotice;
        _client.Appraised += OnAppraisedForTarget;
        _hud.CombatTextTargetAnchor = CombatTextAnchor;
        _hud.CombatTextSelfAnchor = () => _client.PlayerGuid is { } me && _markers.TryGetValue(me, out var own) ? OverHead(own) : null;

        // Anything that arrived before this screen existed.
        foreach (var obj in _client.Objects.Values.ToList()) Arrive(obj, Warm(obj));
    }

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.ViewDistance) or "*") _terrain.Radius = GameSettings.Current.ViewDistance;
    }

    private double _detailsIn = 5;

    /// <summary>Reads palettes for the loot rules on colour, each once.</summary>
    private static Func<uint, uint[]?> PaletteColors(AcClient.Core.Dat.DatDatabase files)
    {
        var read = new System.Collections.Concurrent.ConcurrentDictionary<uint, uint[]?>();
        return id => read.GetOrAdd(id, static (id, files) =>
        {
            try { return files.Read(id) is { } data ? AcClient.Core.Dat.Textures.Palette.Parse(data).Colors : null; }
            catch (Exception e) when (e is System.IO.InvalidDataException or System.IO.EndOfStreamException) { return null; }
        }, files);
    }

    /// <summary>Level and whereabouts for the character select cards.</summary>
    private void RememberDetails()
    {
        if (_client.Player is not { } me || string.IsNullOrEmpty(me.Name)) return;
        _main.Looks.RememberDetails(_client.Account, me.Name, _client.Sheet.Level, Virindi.Ui.Quests.QuestJournal.PlaceOf(me.Position));
    }

    public override void _ExitTree()
    {
        RememberDetails();
        WindowPlaces.End();
        GameSettings.Changed -= OnSettingChanged;
        // These process-wide hooks otherwise keep this character's HUD and inventory alive.
        RynthCore.Engine.RynthUi.WorldMapShown = null;
        RynthCore.Engine.RynthUi.ToggleWorldMap = null;
        RynthCore.Engine.RynthUi.OpenCharacter = null;
        OptionsWindow.ReadOption = null;
        OptionsWindow.SetOption = null;
        _client.ObjectAdded -= OnObjectAdded;
        _client.ObjectMoved -= OnObjectMoved;
        _client.ObjectRemoved -= OnObjectRemoved;
        _client.Chat -= OnChat;
        _client.SheetChanged -= OnSheetChanged;
        _client.EnchantmentsChanged -= OnSpellsChanged;
        _client.ObjectMotionChanged -= OnMotionChanged;
        _client.ObjectAppearanceChanged -= OnAppearanceChanged;
        _client.ObjectHeldChanged -= OnObjectAdded;
        _client.InventoryChanged -= OnInventoryChangedForHeld;
        _client.HealthUpdated -= OnHealthUpdated;
        if (_audio is not null) _client.SoundPlayed -= _audio.OnServerSound;
        _client.UnhandledMessage -= OnUnhandled;
        _client.ScriptPlayed -= OnScriptPlayed;
        _client.EffectPlayed -= OnEffectPlayed;
        _client.ObjectMoveToOrdered -= OnMoveToOrdered;
        _client.PlayerTeleportStarted -= OnTeleportStarted;
        _client.PlayerTeleportEnded -= OnTeleportEnded;
        _client.ObjectVectorChanged -= OnVectorChanged;
        _client.CombatNotice -= OnCombatNotice;
        _client.Appraised -= OnAppraisedForTarget;
        _audio?.StopAll();
    }

    /// <summary>Another object was told to turn (an NPC facing whoever talks to it): turn its marker.</summary>
    private void OnMoveToOrdered(uint guid, MovementType type, MotionTarget target) => _main.Post(this, () =>
    {
        if (guid == _client.PlayerGuid || !_markers.TryGetValue(guid, out var marker) || marker.Dying) return;
        float? heading = type switch
        {
            MovementType.TurnToHeading => target.Heading * MathF.PI / 180f,
            MovementType.TurnToObject => HeadingFromTo(marker.Object, target.TargetGuid),
            _ => null,
        };
        if (heading is { } h) marker.FaceHeading(h);
        ObjectMarker? Goal() => _markers.TryGetValue(target.TargetGuid, out var t) && GodotObject.IsInstanceValid(t) ? t : null;
        if (type == MovementType.TurnToObject) marker.FaceTarget(Goal);
        else if (type == MovementType.MoveToObject) marker.Chase(Goal, target);
        else if (type == MovementType.MoveToPosition) marker.GoTo(new AcClient.Core.World.Position(target.Cell, target.Origin, System.Numerics.Quaternion.Identity), target);
        else if (type == MovementType.General) marker.StickTo(Goal);
    });

    private float? HeadingFromTo(WorldObject from, uint toGuid)
    {
        if (from.Position is not { } a) return null;
        System.Numerics.Vector3 b;
        if (toGuid == _client.PlayerGuid && _player.PredictedPosition is { } own) b = own.Global;
        else if (_client.Objects.TryGetValue(toGuid, out var to) && to.Position is { } p) b = p.Global;
        else return null;
        var d = b - a.Global;
        return d.X * d.X + d.Y * d.Y < 1e-4f ? null : MathF.Atan2(d.X, d.Y);
    }

    private void OnScriptPlayed(uint guid, uint script) => _main.Post(this, () =>
    {
        if (!Drawn(guid, out var m)) { EffectLog.Write($"script 0x{script:X8} for unknown object 0x{guid:X8}"); return; }
        bool played = m.EnsureEffects(_effects).Play(script);
        EffectLog.Write($"script 0x{script:X8} on {m.Object.Name} (0x{guid:X8}): " + (played ? "playing" : "could not be read"));
    });

    private double _barrierGlowAt;

    /// <summary>The glow on you as you walk into a private house's barrier, once a second while you push (Options > Character).</summary>
    private void OnStoppedByHouse(uint house)
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _barrierGlowAt || _client.PlayerGuid is not { } me || _client.Option(AcClient.Core.World.Character.CharacterOption.HideHouseBarriers) == true) return;
        _barrierGlowAt = now + 1;
        uint type = _client.Objects.TryGetValue(house, out var o) && AcClient.Core.Dat.Effects.PlayScriptType.IsBarrier(o.DefaultScriptType)
            ? o.DefaultScriptType : AcClient.Core.Dat.Effects.PlayScriptType.RestrictionBlue;
        OnEffectPlayed(me, type, 1f);
    }

    private void OnEffectPlayed(uint guid, uint type, float intensity) => _main.Post(this, () =>
    {
        if (!Drawn(guid, out var m)) { EffectLog.Write($"effect 0x{type:X} for unknown object 0x{guid:X8}"); return; }
        if (type is AcClient.Core.Dat.Effects.PlayScriptType.Explode or AcClient.Core.Dat.Effects.PlayScriptType.ProjectileCollision
            && m.Object.Velocity != default)
            StopProjectile(m);
        var setup = _main.Models!.Library.GetSetup(m.Object.SetupId);
        uint table = m.Object.PhysicsScriptTableId != 0 ? m.Object.PhysicsScriptTableId : setup?.DefaultScriptTable ?? 0;
        var player = m.EnsureEffects(_effects);
        bool played = table != 0 && player.PlayType(table, type, intensity);
        // Characters and creatures whose table the server didn't send (or that lacks this effect)
        // use the standard character table, which has every spell effect.
        bool fallback = false;
        if (!played && (m.Object.IsPlayer || m.Object.IsCreature) && table != CharacterScriptTable)
            played = fallback = player.PlayType(CharacterScriptTable, type, intensity);
        EffectLog.Write($"effect 0x{type:X} x{intensity:F2} on {m.Object.Name} (0x{guid:X8}): table 0x{table:X8}"
            + (fallback ? ", played from the character table" : played ? ", playing" : ", nothing to play"));
    });

    // Network thread -> main thread.
    private void OnObjectAdded(WorldObject obj)
    {
        var warm = Warm(obj);
        _main.Post(this, () => Arrive(obj, warm));
    }
    private void OnObjectMoved(WorldObject obj) => _main.Post(this, () => Move(obj));
    private void OnObjectRemoved(uint guid) => _main.Post(this, () => Remove(guid));
    private void OnChat(ChatLine line) => _main.Post(this, () =>
    {
        if (_quests.Offer(line))
        {
            // Quest stamps the player didn't ask for: kept out of chat, but plugins still read them
            // (RynthAi's getqueststatus[] is built from these lines).
            _plugins.Hides(line);
            return;
        }
        _bugs.Note(line);
        _selections.Note(line);
        _hud.OnChat(line);
    });
    private void OnSheetChanged(CharacterSheet sheet) => _main.Post(this, () => _hud.OnSheetChanged(sheet));
    // A buff or its end changes the vitals' maximums.
    private void OnSpellsChanged()
    {
        _main.Post(this, () =>
        {
            _hud.OnSheetChanged(_client.Sheet);
            GetChildren().OfType<Virindi.Ui.Character.CharacterWindowLayer>().FirstOrDefault()?.Window.SpellsChanged();
        });
    }
    private void OnCombatNotice(AcClient.Core.World.Combat.CombatNotice notice) => _main.Post(this, () =>
    {
        _selections.Note(notice);
        _hud.OnCombatNotice(notice);
    });

    /// <summary>An assess of the current target reveals its level for the target frame.</summary>
    private void OnAppraisedForTarget(AcClient.Core.World.Appraisal.ItemAppraisal a) => _main.Post(this, () =>
    {
        if (a.Guid == _client.PlayerGuid) _characterWindow?.InfoArrived();
        if (a.Guid == _targetGuid && a.Int(25) is int level && level > 0) _hud.SetTargetLevel(level);
    });

    /// <summary>
    /// Where combat text about <paramref name="name"/> rises: over your target if that is who it
    /// is (or no name is given), else over the nearest creature of that name; null if off screen.
    /// </summary>
    private Vector2? CombatTextAnchor(string? name)
    {
        if (_targetGuid is { } t && _markers.TryGetValue(t, out var target) && (name is null || target.Object.Name == name))
            return OverHead(target);
        if (name is null) return null;
        var near = _markers.Values.Where(m => m.Object.Name == name && m.Object.Guid != _client.PlayerGuid)
            .OrderBy(m => m.GlobalPosition.DistanceSquaredTo(_camera.Target)).FirstOrDefault();
        return near is null ? null : OverHead(near);
    }

    /// <summary>The screen point just above a marker's head, or null when it is behind the camera or off screen.</summary>
    private Vector2? OverHead(ObjectMarker marker)
    {
        var head = marker.GlobalPosition + new Vector3(0, Math.Max(marker.PickHeight, 1f) + 0.3f, 0);
        if (_camera.IsPositionBehind(head)) return null;
        var at = _camera.UnprojectPosition(head);
        return GetViewport().GetVisibleRect().HasPoint(at) ? at : null;
    }

    private void OnMotionChanged(uint guid, MotionState state) => _main.Post(this, () =>
    {
        if (state.ForwardCommand == AcClient.Core.Dat.Animation.AnimationSequencer.Dead) Died(guid);
        if (!_markers.TryGetValue(guid, out var marker)) return;
        // Our own character animates from local input (the server's echo would lag behind it),
        // but the server's one-shot actions, like spell gestures, still play on it.
        if (guid != _client.PlayerGuid) marker.SetMotion(state);
        marker.PlayActions(state);
    });

    private void OnAppearanceChanged(uint guid, AcClient.Core.World.Appearance.ObjDesc desc) =>
        _main.Post(this, () =>
        {
            if (!_markers.TryGetValue(guid, out var marker)) return;
            marker.SetAppearance(desc);
            if (guid == _client.PlayerGuid) _main.Looks.Remember(_client.Account, marker.Object, _client.Sheet.Heritage);
        });

    private void OnHealthUpdated(uint guid, float fraction) =>
        _main.Post(this, () =>
        {
            _knownHealth[guid] = fraction;
            if (guid == _targetGuid) _hud.SetTargetHealth(fraction);
        });

    /// <summary>The last health fraction the server reported for each creature, for the mouse-over card.</summary>
    private readonly Dictionary<uint, float> _knownHealth = new();
    private double _hoverTimer;
    private uint? _hoverGuid;

    /// <summary>
    /// The mouse-over card: what is under the cursor, unless the mouse is over the HUD, turning
    /// the camera, or the player is typing. Rechecked twenty times a second.
    /// </summary>
    private uint? _hoverNameGuid;

    /// <summary>The name over the object under the mouse shows while it is there.</summary>
    private void HoverName(uint? guid)
    {
        if (guid == _hoverNameGuid) return;
        if (_hoverNameGuid is { } was && _markers.TryGetValue(was, out var before)) before.Hovered = false;
        _hoverNameGuid = guid;
        if (guid is { } g && _markers.TryGetValue(g, out var now)) now.Hovered = true;
    }

    private void UpdateHover(double delta)
    {
        if ((_hoverTimer -= delta) > 0) return;
        _hoverTimer = 0.05;
        var viewport = GetViewport();
        var mouse = viewport.GetMousePosition();
        WorldObject? over = null;
        if (Input.MouseMode == Input.MouseModeEnum.Visible && !_menu.IsOpen && viewport.GuiGetHoveredControl() is null)
            over = Pick(mouse, includeSelf: true);
        HoverName(over?.Guid);
        if (over is null) { _hoverGuid = null; _hud.ShowWorldTooltip(null, default, mouse); return; }

        // A first look at a creature or player asks the server once, so level and allegiance fill in.
        if (over.Guid != _hoverGuid && (over.IsCreature || over.IsPlayer) && !_client.Appraisals.ContainsKey(over.Guid))
            try { _client.Appraise(over.Guid); } catch (Exception) { /* not connected */ }
        _hoverGuid = over.Guid;

        _client.Appraisals.TryGetValue(over.Guid, out var appraisal);
        float? health = _knownHealth.TryGetValue(over.Guid, out var h) ? h : appraisal?.Creature is { MaxHealth: > 0 } c ? (float)c.Health / c.MaxHealth : null;
        bool fellow = _client.Social.Fellowship?.Find(over.Guid) is not null;
        bool self = over.Guid == _client.PlayerGuid;
        _client.Motions.TryGetValue(over.Guid, out var motion);
        var lines = AcClient.Core.World.Appraisal.HoverInfo.Build(over, appraisal, health, fellow, self, motion);
        _hud.ShowWorldTooltip(lines, HoverNameColour(over, appraisal, fellow), mouse);
    }

    private Color HoverNameColour(WorldObject o, AcClient.Core.World.Appraisal.ItemAppraisal? a, bool fellow)
    {
        var reaction = Virindi.Ui.Hud.FrameReactions.Of(o, fellow);
        if (reaction != Virindi.Ui.Hud.FrameReaction.Object)
            return Virindi.Ui.Hud.FrameReactions.ColourOf(reaction).Lightened(0.25f);
        if (o.IsDoor || Virindi.Ui.Hud.FrameReactions.Of(o) == Virindi.Ui.Hud.FrameReaction.Object && o.Details.Value is null)
            return Virindi.Ui.Palette.Text;
        var quality = AcClient.Core.World.Appraisal.ItemTooltips.Quality(o.Details, a, id => _main.Dats is { } d ? Virindi.Ui.Combat.SpellData.For(d).Spell(id)?.Name : null);
        return Virindi.Ui.Inventory.ItemTooltipView.QualityColour(quality);
    }

    // ------------------------------------------------------------------ objects

    /// <summary>@objinfo for the selected object: model ids, where it is and what was drawn.</summary>
    private string? ObjectInfo()
    {
        if (_targetGuid is not { } guid || !_client.Objects.TryGetValue(guid, out var o)) return null;
        var lines = new List<string>
        {
            $"{o.Name}: guid 0x{o.Guid:X8}, setup 0x{o.SetupId:X8}, scale {(o.Scale > 0 ? o.Scale : 1):0.##}, physics state 0x{(uint)o.PhysicsState:X8}, type {o.Type}",
        };
        if (o.Position is { } at)
        {
            string where = $"at 0x{at.Cell:X8} [{at.Local.X:0.##} {at.Local.Y:0.##} {at.Local.Z:0.##}]";
            if (_player.PredictedPosition is { } me) where += $", {System.Numerics.Vector3.Distance(me.Global, at.Global):0.#} m from you";
            lines.Add(where);
        }
        else lines.Add(o.IsInWorld ? "in the world but with no position" : "not in the world");
        lines.Add(_markers.TryGetValue(guid, out var marker)
            ? $"{marker.Describe()}{(marker.IsVisibleInTree() ? "" : ", hidden")}"
            : "not drawn (no marker)");
        // Whether it has wandered from where the server has it, and what could have moved it.
        if (marker is not null && o.Position is { } server)
        {
            var off = marker.Position - AcSpace.ToGodot(server);
            lines.Add($"drawn {new Vector2(off.X, off.Z).Length():0.##} m aside and {off.Y:+0.##;-0.##;0} m up from the server's position; "
                + $"velocity [{o.Velocity.X:0.##} {o.Velocity.Y:0.##} {o.Velocity.Z:0.##}], motion table 0x{o.MotionTableId:X8}");
        }
        return string.Join("\n", lines);
    }

    // Objects that arrived but aren't drawn yet. A town or a busy dungeon sends hundreds at once, and building
    // them all in one frame froze the game for a second or more on entering the world.
    private readonly Dictionary<uint, (WorldObject Object, Task Warm)> _waiting = new();
    private readonly List<WorldObject> _nearby = new();
    private double _placedMs;
    private ulong _placementFrame;

    private void BeginPlacementFrame()
    {
        ulong frame = Engine.GetProcessFrames();
        if (frame == _placementFrame) return;
        _placementFrame = frame;
        _placedMs = 0;
    }
    private const double PlaceBudgetMs = 5, HurryPlaceBudgetMs = 8;

    /// <summary>Reads an object's model, textures and motions in the background, so that placing it is quick. Any thread.</summary>
    private Task Warm(WorldObject obj) => obj.IsInWorld
        ? ObjectMarker.Warm(obj, _main.Models!, _effects) : Task.CompletedTask;

    // Keep the task with this arrival. Retiring an old marker must not discard the new model's read.
    private void Arrive(WorldObject obj, Task? warm = null)
    {
        BeginPlacementFrame();
        warm ??= Warm(obj);
        bool now = !obj.IsInWorld || obj.Guid == _client.PlayerGuid
            || (warm.IsCompleted && _waiting.Count == 0 && !_portal.IsActive && _placedMs < PlaceBudgetMs);
        if (now) { PlaceTimed(obj); return; }
        Remove(obj.Guid);
        _waiting[obj.Guid] = (obj, warm);
    }

    private void PlaceTimed(WorldObject obj)
    {
        BeginPlacementFrame();
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        Place(obj);
        _placedMs += System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    }

    /// <summary>Draws as many of the waiting objects as this frame has time for, the nearest first.</summary>
    private void PlaceWaiting()
    {
        BeginPlacementFrame();
        if (_waiting.Count == 0) return;
        using var watch = FrameWatch.Time("new objects");
        double budget = _terrain.Hurry ? HurryPlaceBudgetMs : PlaceBudgetMs;
        if (_placedMs >= budget) return;
        var here = (_player.PredictedPosition ?? _client.Player?.Position)?.Global ?? default;
        // Those still being read wait their turn.
        foreach (var obj in _waiting.Values.Where(entry => entry.Warm.IsCompleted).Select(entry => entry.Object)
                     .OrderBy(o => o.Position is { } p ? System.Numerics.Vector3.DistanceSquared(p.Global, here) : 0).ToList())
        {
            PlaceTimed(obj);
            if (_placedMs >= budget) break;
        }
    }

    /// <summary>An object something is about to happen to: draws it now if it was still waiting.</summary>
    private bool Drawn(uint guid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ObjectMarker? marker)
    {
        if (_waiting.TryGetValue(guid, out var entry)) PlaceTimed(entry.Object);
        return _markers.TryGetValue(guid, out marker);
    }

    private void Place(WorldObject obj)
    {
        Remove(obj.Guid);
        if (!obj.IsInWorld)
        {
            if (obj.IsHeldInHand) Hold(obj);
            return;
        }

        bool isSelf = obj.Guid == _client.PlayerGuid;
        Landmarks.Remember(obj, _terrain.IsDungeon);
        var marker = new ObjectMarker(obj, isSelf, _main.Models!, _effects) { Targeted = obj.Guid == _targetGuid, Hovered = obj.Guid == _hoverNameGuid };
        _markers[obj.Guid] = marker;
        _objectRoot.AddChild(marker);
        // Lit objects light their surroundings, under the sky mostly at night; a portal always does.
        if ((obj.PhysicsState & AcClient.Core.World.Interaction.PhysicsState.LightingOn) != 0 && obj.Position is { } spot)
            marker.AddLights(IsUnderground(spot.Cell) || ((obj.Type & ItemType.Portal) != 0 && GameSettings.Current.Lighting != LightingSetting.Classic)
                ? null : spot.IsIndoors);

        if (_client.Motions.TryGetValue(obj.Guid, out var motion) && !isSelf) marker.SetMotion(motion);
        if (isSelf)
        {
            EffectLog.Write($"you: 0x{obj.Guid:X8} setup 0x{obj.SetupId:X8} effect table 0x{obj.PhysicsScriptTableId:X8} motion table 0x{obj.MotionTableId:X8}");
            _main.Looks.Remember(_client.Account, obj, _client.Sheet.Heritage);
            OnPlayerMoved(obj, arrived: true);
        }
        marker.LetFall((x, y) => _terrain.HasCollision(x, y, settleFrames: 3));
        marker.Sync();

        // What it holds (a bow, a sword, a shield): those items may have arrived first.
        foreach (var item in _client.Objects.Values.ToList())
            if (item.IsHeldInHand && item.WielderId == obj.Guid) Hold(item);
    }

    // Items drawn in a hand: item guid -> holder guid. Their markers are children of the holder's.
    private readonly Dictionary<uint, uint> _heldBy = new();

    /// <summary>Draws an item in its holder's hand, if the holder is drawn and has that hand.</summary>
    private void Hold(WorldObject item)
    {
        if (!_markers.TryGetValue(item.WielderId, out var holder)) return;
        var marker = new ObjectMarker(item, false, _main.Models!, _effects);
        if (holder.Hold(marker, item.ParentLocation)) _heldBy[item.Guid] = item.WielderId;
        else marker.QueueFree();
    }

    /// <summary>Stops drawing an item in a hand.</summary>
    private void Unhold(uint item)
    {
        if (_heldBy.Remove(item, out var holder) && _markers.TryGetValue(holder, out var marker)) marker.Drop(item);
    }

    /// <summary>An item unwielded into a pack leaves the hand it was drawn in.</summary>
    private void OnInventoryChangedForHeld() => _main.Post(this, () =>
    {
        foreach (var (item, holder) in _heldBy.ToList())
            if (!_client.Objects.TryGetValue(item, out var o) || !o.IsHeldInHand || o.WielderId != holder) Unhold(item);
    });

    private void Move(WorldObject obj)
    {
        if (!_markers.TryGetValue(obj.Guid, out var marker))
        {
            if (!_waiting.ContainsKey(obj.Guid)) Arrive(obj); // one that waits is drawn where it is by then
            return;
        }
        if (obj.Guid == _client.PlayerGuid)
        {
            OnPlayerMoved(obj, arrived: false);
            if (_player.PredictedPosition is not null) return; // the prediction places our own marker
        }
        marker.Sync();
    }

    /// <summary>The server set an object spinning (or stopped it).</summary>
    private void OnVectorChanged(uint guid, System.Numerics.Vector3 velocity, System.Numerics.Vector3 omega) => _main.Post(this, () =>
    {
        if (_markers.TryGetValue(guid, out var marker)) marker.Spin(omega);
    });

    private void Remove(uint guid)
    {
        _waiting.Remove(guid);
        Unhold(guid);
        if (_knownHealth.TryGetValue(guid, out float health) && health <= 0) Died(guid); // its death animation never came
        _dead.Remove(guid);
        if (_markers.Remove(guid, out var marker))
        {
            foreach (var item in marker.HeldItems) _heldBy.Remove(item); // freed with their holder
            marker.QueueFree();
        }
    }

    /// <summary>Server-reported player position: re-centres the world and handles arrival.</summary>
    private void OnPlayerMoved(WorldObject player, bool arrived)
    {
        if (player.Position is not { } p) return;
        Recentre(p);

        if (!_placed || arrived)
        {
            Follow(p);
            _camera.FaceHeading(p.Heading);
            _portal.Arrive();
            _placed = true;
        }
        else if (_player.PredictedPosition is null)
        {
            Follow(p);
        }
    }

    private const uint JumpSkillId = 22;

    /// <summary>The player's jump skill with buffs, and what their burden leaves of it; null until the server has sent the sheet.</summary>
    private (int, float)? JumpAbility(AcClient.Core.World.Character.SkillInfo? info)
    {
        if (info is null) return null;
        int carried = _client.Inventory.TotalBurden;
        var stats = _client.Character;
        lock (stats.SyncRoot)
        {
            if (!stats.Loaded) return null;
            int capacity = _client.BurdenCapacity;
            return ((int)AcClient.Core.World.Combat.BuffedSkills.Skill(stats, JumpSkillId, info, _client.Enchantments),
                AcClient.Core.World.Movement.MotionSpeeds.BurdenFactor(AcClient.Core.World.Inventory.Burden.Fraction(carried, capacity)));
        }
    }

    /// <summary>Locally predicted player position, every physics tick while moving.</summary>
    private void OnPredictedMove(AcClient.Core.World.Position p)
    {
        Recentre(p);
        Follow(p);
        if (_client.PlayerGuid is { } self && _markers.TryGetValue(self, out var marker)) marker.SyncTo(p);
    }

    private void Follow(AcClient.Core.World.Position p)
    {
        _terrain.LoadAround(p.LandblockX, p.LandblockY);
        _camera.Target = AcSpace.ToGodot(p);
        _camera.TargetHeading = p.Heading;
        _hud.SetPlayerPosition(p);
    }

    private void Recentre(AcClient.Core.World.Position p)
    {
        // Keep Godot's origin near the player: re-centre on first arrival or after a long jump.
        var offset = p.Global - AcSpace.Origin;
        if (!_placed || Math.Abs(offset.X) > 2000 || Math.Abs(offset.Y) > 2000)
        {
            AcSpace.Origin = new System.Numerics.Vector3(p.LandblockX * 192f, p.LandblockY * 192f, 0);
            _terrain.Reposition();
            foreach (var marker in _markers.Values) marker.Sync(jump: true);
            if (_player.PredictedPosition is { } predicted && _client.PlayerGuid is { } self && _markers.TryGetValue(self, out var own))
                own.SyncTo(predicted);
        }
    }

    // ------------------------------------------------------------------ frame loop and input

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("world");
        // Keep the portal's large terrain burst off a plugin's login and first tick.
        _terrain.Hurry = _portal.IsActive && !_plugins.StartupPending;
        PlaceWaiting();
        // The server may send our character before saying which one is us (PlayerCreate): it was
        // then drawn as a stranger and nothing placed the world, which stayed black until the first
        // step. Once we know who we are, draw it again as ourselves, which places the world.
        if (!_placed && _client.PlayerGuid is { } self && _client.Objects.TryGetValue(self, out var me) && me.IsInWorld && me.Position is not null)
            Place(me);
        if ((_detailsIn -= delta) <= 0) { _detailsIn = 30; RememberDetails(); }
        _minimapTimer -= delta;
        if (_minimapTimer <= 0)
        {
            _minimapTimer = 0.25;
            _nearby.Clear();
            foreach (var marker in _markers.Values) _nearby.Add(marker.Object);
            _hud.SetNearbyObjects(_nearby);
        }
        AnimateOwnCharacter();
        UpdateHover(delta);

        _ambienceTimer -= delta;
        if (_ambienceTimer <= 0 && _player.PredictedPosition is { } here)
        {
            _ambienceTimer = 1.0;
            _audio.UpdateAmbience(here, _main.Dats!.GetLandblock);
            MusicPlayer.Instance?.At(_hud.InDungeon ? AcClient.Core.World.Map.MusicPlace.Dungeon
                : AcClient.Core.World.Map.Towns.Near(here.Global.X, here.Global.Y) is not null ? AcClient.Core.World.Map.MusicPlace.Town
                : AcClient.Core.World.Map.MusicPlace.Wilderness);
        }
    }

    private const uint FallingMotion = 0x40000015;

    /// <summary>
    /// /logout or the menu's Character Select: the server plays the logout (about 6 seconds),
    /// then back to character select on the same connection, no password needed.
    /// </summary>
    private async void LogOutToCharacterSelect()
    {
        if (_client.LoggingOut || _client.Stage != ClientStage.InWorld) return;
        _hud.Alert("Logging out…", AcClient.Core.World.Combat.AlertSeverity.Notice);
        try
        {
            await _client.LogOutToCharacterSelectAsync();
            _main.ShowCharacterSelect();
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or IOException or OperationCanceledException)
        {
            _hud.Alert($"Couldn't log out ({e.Message}).", AcClient.Core.World.Combat.AlertSeverity.Error);
        }
    }

    /// <summary>Plays walk/run/turn on our own character from the motion we are sending.</summary>
    private void AnimateOwnCharacter()
    {
        // The keys we send (WalkForward + Run, speed 1) as the server interprets them (RunForward
        // at the run rate, ...), with speeds that make the feet cover ground as fast as the
        // prediction moves us.
        // Out of combat we always stand at peace. The server's stance can lag behind or come back
        // wrong (a swing still being resolved when peace mode is chosen arrives after the peace
        // stance and carries the combat one), which left the character in its fighting pose.
        if (!_combat.InCombat && _player.Motion.Stance != AcClient.Core.Messages.MotionCommands.NonCombat)
            _player.Motion.Stance = AcClient.Core.Messages.MotionCommands.NonCombat;
        var motion = AcClient.Core.World.Movement.MotionSpeeds.AnimationState(_player.Motion.State, _player.Motion.RunRate) with
        {
            // The live stance, which the server sets when combat mode changes (the weapon's style);
            // the sent state only catches up on the next movement message.
            Stance = _player.Motion.Stance != 0 ? _player.Motion.Stance : MotionState.Idle.Stance,
        };
        // In the air: the motion table's takeoff link into the falling loop, and on landing its
        // link back to standing, walking or running.
        if (_player.Airborne)
            motion = motion with { ForwardCommand = FallingMotion, ForwardSpeed = 1f, SideStepCommand = null, TurnCommand = null };
        if (motion == _ownMotion) return;
        _ownMotion = motion;
        if (_client.PlayerGuid is { } self && _markers.TryGetValue(self, out var marker)) marker.SetMotion(motion);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_hud.IsTypingChat) return;
        var interaction = Interaction();

        // Left click targets, unless the right button is down too (both buttons = run forward).
        // A double-click also uses what it targets (opens a door, talks to an NPC).
        // A kit or stone picked up: a click in the world uses it on what's under the cursor.
        if (_inventory.Context.Armed is not null && e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } aim)
        {
            if (Pick(aim.Position, includeSelf: true) is { } on) _inventory.Context.UseArmedOn(on.Guid);
            else _inventory.Context.Disarm();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_inventory.Context.Armed is not null && (Keybinds.Matches(e, GameAction.Menu) || e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }))
        {
            _inventory.Context.Disarm();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_inventory.Tinkering.Visible && Keybinds.Matches(e, GameAction.Menu))
        {
            _inventory.Tinkering.Cancel();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_inventory.Salvage.Visible && Keybinds.Matches(e, GameAction.Menu))
        {
            _inventory.Salvage.Close();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_inventory.Vendor.Visible && Keybinds.Matches(e, GameAction.Menu))
        {
            _inventory.Vendor.Close();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (Keybinds.Matches(e, GameAction.GestureWheel) && !_menu.IsOpen && !_portal.IsActive && !_client.LoggingOut)
        {
            _gestures.Open();
            GetViewport().SetInputAsHandled();
            return;
        }
        // Esc closes open inspection windows and the saved spell bars before it opens the game menu.
        if (Keybinds.Matches(e, GameAction.Menu) && (_inspect?.CloseWindows() == true || _combat.CloseSavedBars()))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: true } middle && Pick(middle.Position) is { } thing)
            _plugins.MiddleClicked(thing.Guid); // RynthDefective's Appraisal window
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click && !Input.IsMouseButtonPressed(MouseButton.Right))
        {
            var target = Pick(click.Position);
            SetTarget(target);
            // Godot's own double-click flag, or two clicks on the same thing in quick succession.
            ulong now = Time.GetTicksMsec();
            bool doubleClick = click.DoubleClick || (target is not null && target.Guid == _lastClickGuid && now - _lastClickTime < 450);
            _lastClickGuid = target?.Guid;
            _lastClickTime = now;
            if (doubleClick && target is not null)
            {
                interaction.Use(target);
                _lastClickGuid = null; // a third click starts over
            }
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.Use) && _targetGuid is not null)
        {
            // R uses the target, as the retail client's "use selected" key.
            interaction.UseTarget();
            GetViewport().SetInputAsHandled();
        }
        else if (SelectionKeys(e)) GetViewport().SetInputAsHandled();
        else if (RestKey(e) is { } pose)
        {
            _player.Gesture(pose);
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.PickUp))
        {
            interaction.PickUpSelected(_inventory.Context.Picked);
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.CombatToggle))
        {
            // ` toggles combat mode; the stance follows what is wielded.
            _combat.ToggleCombat();
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.Menu))
        {
            _menu.Open();
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.OpenMap))
        {
            _hud.ToggleWorldMap();
            GetViewport().SetInputAsHandled();
        }
        else if (Keybinds.Matches(e, GameAction.OpenOptions))
        {
            _menu.OpenOptions();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>A person or creature was right-clicked in the world.</summary>
    private event Action<uint>? InspectRequested;

    private Virindi.Ui.Inspect.InspectController? _inspect;
    private Virindi.Ui.Emotes.GestureWheelUi _gestures = null!;

    private readonly AcClient.Core.World.Combat.TabTargeting _tabTargeting = new();
    private readonly AcClient.Core.World.Combat.SelectionMemory _selections = new();

    /// <summary>Where your character is, as predicted (or as the server last said).</summary>
    private AcClient.Core.World.Position? Here() => _player.PredictedPosition
        ?? (_client.PlayerGuid is { } self && _client.Objects.TryGetValue(self, out var me) ? me.Position : null);

    private static uint? RestKey(InputEvent e) =>
        Keybinds.Matches(e, GameAction.Sit) ? AcClient.Core.World.Social.GameCommands.Sit
        : Keybinds.Matches(e, GameAction.Crouch) ? AcClient.Core.World.Social.GameCommands.Crouch
        : Keybinds.Matches(e, GameAction.LieDown) ? AcClient.Core.World.Social.GameCommands.LieDown : null;

    private readonly HashSet<uint> _dead = new(); // creatures seen dying, until they are gone

    /// <summary>
    /// Selects the closest enemy in sight, if the character's "Auto Target" option is on (it is
    /// until turned off); null when there is none.
    /// </summary>
    private uint? AutoTarget()
    {
        if (_client.Option(AcClient.Core.World.Character.CharacterOption.AutoTarget) == false || Here() is not { } p) return null;
        var pick = AcClient.Core.World.Combat.TabTargeting.Closest(_client.Objects.Values, _client.PlayerGuid, p.Global, _dead.Contains, InSight);
        if (pick is not { } guid || !_client.Objects.TryGetValue(guid, out var enemy)) return null;
        SetTarget(enemy);
        return guid;
    }

    /// <summary>A creature died: in combat, "Auto Target" moves on from it to the next one. LifeTank chooses its own.</summary>
    private void Died(uint guid)
    {
        if (!_dead.Add(guid) || guid != _targetGuid || guid == _client.PlayerGuid) return;
        if (_combat.InCombat && !_lifeTank.Engine.Running && !_portal.IsActive) AutoTarget();
    }

    /// <summary>The original client's examine and selection keys. True if <paramref name="e"/> was one.</summary>
    private bool SelectionKeys(InputEvent e)
    {
        if (Keybinds.Matches(e, GameAction.Examine))
        {
            // The last thing picked, in the packs or in the world.
            if (_inventory.Context.Picked is var item and not 0 && _client.Objects.ContainsKey(item)) InspectRequested?.Invoke(item);
            else if (_targetGuid is { } target) InspectRequested?.Invoke(target);
            else _hud.Alert("Select something to examine first.", AcClient.Core.World.Combat.AlertSeverity.Notice);
            return true;
        }
        if (Keybinds.Matches(e, GameAction.SelectSelf))
        {
            if (_client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var self)) SetTarget(self);
            return true;
        }
        if (Keybinds.Matches(e, GameAction.SelectPrevious))
        {
            if (_selections.Previous is { } before && _client.Objects.TryGetValue(before, out var previous)) SetTarget(previous);
            else _hud.Alert(_selections.Previous is null ? "Nothing was selected before." : "What you had selected before is gone.", AcClient.Core.World.Combat.AlertSeverity.Notice);
            return true;
        }
        if (Keybinds.Matches(e, GameAction.SelectLastAttacker))
        {
            if (Here() is { } p && _selections.FindLastAttacker(_client.Objects.Values, _client.PlayerGuid, p.Global) is { } guid && _client.Objects.TryGetValue(guid, out var attacker)) SetTarget(attacker);
            else _hud.Alert(_selections.LastAttacker is { } name ? $"{name} is gone." : "Nothing has attacked you yet.", AcClient.Core.World.Combat.AlertSeverity.Notice);
            return true;
        }
        return false;
    }

    /// <summary>Makes <paramref name="target"/> the target (null clears it): ring, HUD frame, health.</summary>
    private void SetTarget(WorldObject? target)
    {
        if (target is not null && target.Guid != _targetGuid) UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiNewTargetSelected);
        if (_targetGuid is { } was && _markers.TryGetValue(was, out var before)) before.Targeted = false;
        _targetGuid = target?.Guid;
        _selections.Selected(_targetGuid);
        _inventory?.Context.Pick(0); // the last thing selected is the one that counts
        if (target is not null && _markers.TryGetValue(target.Guid, out var now)) now.Targeted = true;
        _targetRing.SetTarget(target is not null && _markers.TryGetValue(target.Guid, out var picked) ? picked : null);
        _hud.SetTarget(target);
        if (target is not null && _client.Appraisals.TryGetValue(target.Guid, out var known) && known.Int(25) is int level && level > 0)
            _hud.SetTargetLevel(level);
        Interaction().Select(target);
        if (target is { IsCreature: true }) _client.QueryHealth(target.Guid);
    }

    /// <summary>
    /// Tab / Shift+Tab / Backspace targeting. In _Input so the GUI's Tab focus-cycling doesn't eat
    /// it, but left alone while a text box has the keyboard.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } || _hud.IsTypingChat || _menu.IsOpen) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        if (Keybinds.Matches(e, GameAction.TradeWithTarget)) { GetViewport().SetInputAsHandled(); _hud.TradeWithTarget(); return; }
        foreach (var (group, plural, cycler, nearestAction, nextAction, previousAction) in Cyclers())
        {
            bool previous = Keybinds.Matches(e, previousAction);
            bool next = !previous && Keybinds.Matches(e, nextAction);
            bool nearest = !previous && !next && Keybinds.Matches(e, nearestAction);
            if (!previous && !next && !nearest) continue;
            GetViewport().SetInputAsHandled();

            if (Here() is not { } p) return;
            var objects = _client.Objects.Values;
            uint? pick = nearest ? cycler.Nearest(objects, _client.PlayerGuid, p.Global, p.Heading)
                : previous ? cycler.Previous(objects, _client.PlayerGuid, p.Global, p.Heading, _targetGuid)
                : cycler.Next(objects, _client.PlayerGuid, p.Global, p.Heading, _targetGuid);
            if (pick is null) { _hud.OnChat(new ChatLine(ChatMessageType.System, "", $"There are no {plural} nearby.")); return; }
            if ((pick != _targetGuid || _inventory.Context.Picked != 0) && _client.Objects.TryGetValue(pick.Value, out var found)) SetTarget(found);
            return;
        }
    }

    private readonly Dictionary<string, AcClient.Core.World.Combat.ITargetCycler> _groupCyclers = new();

    /// <summary>Each targeting group with its own cycler (each remembers its own round) and keys.</summary>
    private IEnumerable<(string Group, string Plural, AcClient.Core.World.Combat.ITargetCycler Cycler, string Nearest, string Next, string Previous)> Cyclers()
    {
        yield return ("enemy", "enemies", _tabTargeting, GameAction.TargetNearestEnemy, GameAction.TargetNextEnemy, GameAction.TargetPreviousEnemy);
        foreach (var (group, plural) in GameAction.TargetGroups)
        {
            if (!_groupCyclers.TryGetValue(group, out var cycler))
            {
                Func<WorldObject, uint?, bool> counts = group switch
                {
                    "being" => AcClient.Core.World.Combat.TargetGroups.NpcOrEnemy,
                    "player" => AcClient.Core.World.Combat.TargetGroups.Player,
                    "npc" => AcClient.Core.World.Combat.TargetGroups.Npc,
                    "item" => AcClient.Core.World.Combat.TargetGroups.Item,
                    _ => AcClient.Core.World.Combat.TargetGroups.Corpse,
                };
                _groupCyclers[group] = cycler = group == "being" ? new AcClient.Core.World.Combat.RoundTargeting(counts) : new AcClient.Core.World.Combat.TabTargeting(counts);
            }
            yield return (group, plural, cycler, GameAction.TargetNearest(group), GameAction.TargetNext(group), GameAction.TargetPrevious(group));
        }
    }

    /// <summary>The object whose marker is drawn nearest the cursor, if any is close enough.</summary>
    /// <param name="includeSelf">Also your own character, when nothing else is under the cursor.</param>
    /// <summary>
    /// Objects picked by their whole drawn shape rather than a circle round their middle: doors,
    /// gates and other use-to-open things, portals, life stones, chests.
    /// </summary>
    private static bool IsWholeShapePick(WorldObject o) =>
        AcClient.Core.World.Interaction.Interactions.Classify(o) is AcClient.Core.World.Interaction.InteractionKind.Door
            or AcClient.Core.World.Interaction.InteractionKind.Portal or AcClient.Core.World.Interaction.InteractionKind.LifeStone
            or AcClient.Core.World.Interaction.InteractionKind.Switch or AcClient.Core.World.Interaction.InteractionKind.Container;

    /// <summary>Monsters, NPCs, vendors, other players and corpses: picked anywhere on their body (see <see cref="ScreenPick"/>).</summary>
    private static bool IsBodyPick(WorldObject o) =>
        AcClient.Core.World.Interaction.Interactions.Classify(o) is AcClient.Core.World.Interaction.InteractionKind.Creature
            or AcClient.Core.World.Interaction.InteractionKind.Npc or AcClient.Core.World.Interaction.InteractionKind.Vendor
            or AcClient.Core.World.Interaction.InteractionKind.Player or AcClient.Core.World.Interaction.InteractionKind.Corpse;

    // The original client's panels as plugins number them, and Virindi's window for each.
    private int PluginPanel(int panel, int what)
    {
        (string Action, bool Open)? window = panel switch
        {
            7 => (GameAction.OpenInventory, _inventory?.Backpack.Visible == true),
            10 => (GameAction.OpenOptions, _menu.IsOpen),
            11 => (GameAction.OpenCharacter, GetChildren().OfType<Virindi.Ui.Character.CharacterWindowLayer>().FirstOrDefault()?.Window.Visible == true),
            12 => (GameAction.OpenFriends, _hud.Social.Visible),
            13 => (GameAction.OpenSpellbook, _combat.SpellbookVisible),
            16 => (GameAction.OpenMap, _hud.WorldMapShown),
            25 => (GameAction.OpenQuests, _hud.Quests.Visible),
            _ => null,
        };
        if (window is not { } w || !_hud.Menu.Handlers.TryGetValue(w.Action, out var toggle)) return -1;
        if (what == 1 || (what == 2 && !w.Open) || (what == 3 && w.Open)) toggle();
        return w.Open ? 1 : 0;
    }

    private WorldObject? Pick(Vector2 screen, bool includeSelf = false)
    {
        ObjectMarker? self = null;
        var candidates = new List<PickCandidate>();
        foreach (var marker in _markers.Values)
        {
            if (!marker.Visible) continue;
            var middle = marker.GlobalPosition + new Vector3(0, marker.PickHeight / 2, 0);
            if (_camera.IsPositionBehind(middle)) continue;
            var at = _camera.UnprojectPosition(middle);
            if (marker.Object.Guid == _client.PlayerGuid)
            {
                if (includeSelf && at.DistanceTo(screen) < ScreenPick.PointRadius) self = marker;
                continue;
            }
            var shape = IsBodyPick(marker.Object) ? PickShape.Body : IsWholeShapePick(marker.Object) ? PickShape.Outline : PickShape.Point;
            (float, float, float, float)? box = null;
            if (marker.TryScreenRect(_camera, out var rect)) box = (rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y);
            candidates.Add(new PickCandidate(marker.Object.Guid, shape, at.X, at.Y, box, _camera.GlobalPosition.DistanceTo(middle)));
        }
        var chosen = ScreenPick.Choose(screen.X, screen.Y, candidates,
            guid => _client.Objects.TryGetValue(guid, out var o) && AcClient.Core.World.Interaction.Interactions.Classify(o) == AcClient.Core.World.Interaction.InteractionKind.Corpse);
        if (chosen is { } guid && _markers.TryGetValue(guid, out var picked)) return picked.Object;
        return self?.Object;
    }

    private InteractionController? _interaction;

    /// <summary>
    /// The node that handles using things (R, double-click, /usekey) and door state changes.
    /// Created on first use; calling it from _Ready makes it live from the start.
    /// </summary>
    private InteractionController Interaction()
    {
        if (_interaction is null)
        {
            _interaction = new InteractionController(_client, _main, _hud, _markers) { JoinChess = board => _chess?.Join(board) };
            AddChild(_interaction);
        }
        return _interaction;
    }

    // ------------------------------------------------------------------ scenery and overlays

    /// <summary>Dereth's sky, sun and fog, following the server's clock (see <see cref="SkyController"/>).</summary>
    private SkyController CreateEnvironment() => new(_main, () => _client.ServerTime)
    {
        UseShadowSetting = true,
        Underground = () => _player?.PredictedPosition is { } at && IsUnderground(at.Cell) ? AcSpace.ToGodot(at.Global) : null,
    };

    private readonly Dictionary<uint, bool> _underground = new();

    /// <summary>A room with no view of the outside: a dungeon's, or a cellar's.</summary>
    private bool IsUnderground(uint cell)
    {
        if ((cell & 0xFFFF) < AcClient.Core.Dat.Cells.EnvCell.FirstCell) return false;
        if (_underground.TryGetValue(cell, out bool known)) return known;
        try { known = _main.Dats?.Cell.Read(cell) is { } data && !AcClient.Core.Dat.Cells.EnvCell.Parse(data).SeenOutside; }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { known = false; }
        return _underground[cell] = known;
    }

    private readonly Dictionary<uint, (bool Clear, ulong At)> _sight = new();

    /// <summary>
    /// LifeTank's line of sight: a ray from the player's chest to the middle of
    /// <paramref name="target"/> against the world (cells, walls, closed doors, solid scenery;
    /// creatures are on another layer). Answers are kept a third of a second.
    /// </summary>
    private bool InSight(AcClient.Core.World.WorldObject target)
    {
        ulong now = Time.GetTicksMsec();
        if (_sight.TryGetValue(target.Guid, out var known) && now - known.At < 330) return known.Clear;
        bool clear = true;
        if (_client.PlayerGuid is { } me && _markers.TryGetValue(me, out var self) && _markers.TryGetValue(target.Guid, out var other)
            && GetViewport()?.World3D?.DirectSpaceState is { } space)
        {
            var from = self.GlobalPosition + Vector3.Up * 1.2f;
            var to = other.GlobalPosition + Vector3.Up * Math.Max(other.PickHeight * 0.5f, 0.5f);
            var query = PhysicsRayQueryParameters3D.Create(from, to, CollisionCache.WorldLayer);
            query.HitFromInside = false;
            var hit = space.IntersectRay(query);
            // The target's own body counts as reaching it (a lifestone-like solid one).
            clear = hit.Count == 0 || (hit["collider"].AsGodotObject() is Node n && other.IsAncestorOf(n));
        }
        _sight[target.Guid] = (clear, now);
        if (_sight.Count > 400) _sight.Clear();
        return clear;
    }

    /// <summary>True once the landblock the player stands in has its ground and collision built.</summary>
    private bool DestinationReady() =>
        _client.PlayerGuid is { } self && _client.Objects.TryGetValue(self, out var me) && me.Position is { } p
        && _terrain.HasCollision(p.LandblockX, p.LandblockY)
        && _waiting.Count == 0 && _terrain.PendingNearby == 0; // the surroundings too, so nothing pops in as the tunnel fades

    /// <summary>
    /// A projectile hit something (the server played its explosion): it stops flying. With network
    /// delay it has usually flown on a little, so it comes back to where its path passed closest to
    /// the creature it hit, so the burst lands on the target rather than behind it.
    /// </summary>
    private void StopProjectile(ObjectMarker bolt)
    {
        var v = bolt.Object.Velocity;
        bolt.Object.Velocity = default;
        var velocity = new Vector3(v.X, v.Z, -v.Y);
        var end = bolt.Position;
        var start = end - velocity * 0.6f; // where it was 0.6 s ago
        // The creature it reached last on its path is the one it hit (the caster may be on the path too).
        Vector3? best = null;
        float bestAlong = -1f;
        foreach (var other in _markers.Values)
        {
            if (other == bolt || !other.Object.IsCreature) continue;
            var centre = other.Position + new Vector3(0, Math.Max(other.PickHeight * 0.5f, 0.5f), 0);
            var (onPath, along) = ClosestOnSegment(start, end, centre);
            if (onPath.DistanceTo(centre) < 2.5f && along > bestAlong) { bestAlong = along; best = onPath; }
        }
        if (best is { } at) bolt.Position = at;
        bolt.Spend();
    }

    private static (Vector3 Point, float Along) ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1);
        return (a + ab * t, t);
    }

    // Message types the client doesn't handle, each noted once in the effects log (to find what a missing effect arrived as).
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _unhandled = new();

    private void OnUnhandled(AcClient.Core.Messages.GameMessage m)
    {
        string what = $"0x{(uint)m.Opcode:X4} {m.Opcode}";
        if (m.Opcode == AcClient.Core.Messages.Opcode.GameEvent)
        {
            var r = m.Reader();
            r.ReadUInt32(); r.ReadUInt32(); // guid, sequence
            what += $" event 0x{r.ReadUInt32():X4}";
        }
        if (_unhandled.TryAdd(what, true)) EffectLog.Write($"unhandled message {what}");
    }

    /// <summary>The character PhysicsScriptTable: every enchantment, heal and spell-landing effect.</summary>
    private const uint CharacterScriptTable = 0x34000004;

    private void OnTeleportStarted() => _main.Post(this, () =>
    {
        // The lifestone recall (or a portal's) animation is cut off by the teleport: its glow must not come along.
        if (_client.PlayerGuid is { } me && _markers.TryGetValue(me, out var marker)) marker.Effects?.EndTemporaryEffects();
        _portal.Enter(DestinationReady);
    });

    /// <summary>
    /// Landed after a recall or portal. Arrival used to wait for the server to send our character
    /// again, which it doesn't always do: the tunnel then gave up after 8 s ("no arrival") and the
    /// world stayed black until the first step. The landing itself places us now.
    /// </summary>
    private void OnTeleportEnded(AcClient.Core.World.Position landed) => _main.Post(this, () =>
    {
        // Through a portal into a dungeon nothing names: name it after the portal (the minimap's plate).
        if (landed.IsIndoors && _client.TeleportPortalName is { Length: > 0 } portal)
            Virindi.Ui.Map.DungeonNames.Learn(landed.Cell >> 16, portal);
        // A recall's gesture fades the body out: it is back on landing.
        if (_client.PlayerGuid is { } mine && _markers.TryGetValue(mine, out var own)) own.ClearFades();
        if (_client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var self) && self.Position is not null)
            OnPlayerMoved(self, arrived: true);
    });

    private CanvasLayer CreateOverlay()
    {
        var layer = new CanvasLayer { Layer = 10 };
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);

        // Portal space while the world loads; it leaves once the ground around us is ready.
        _portal = new PortalSpace();
        root.AddChild(_portal);
        _portal.Enter(DestinationReady);

        _menu = new EscapeMenu(_main) { CharacterSelect = LogOutToCharacterSelect };
        // Character options kept on the server: the options' Character page.
        OptionsWindow.ReadOption = _client.Option;
        OptionsWindow.SetOption = (option, on) =>
        {
            try { _client.SetOption(option, on); }
            catch (InvalidOperationException) { /* not connected */ }
        };
        root.AddChild(_menu);
        return layer;
    }
}
