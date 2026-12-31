using Godot;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Combat;

namespace Virindi.Ui.Hud;

/// <summary>
/// The in-world HUD: player and target frames top-left, minimap top-right, chat bottom-left,
/// action bar bottom-centre and bag bar bottom-right. Laid out for 1600x900 and anchored to the
/// window edges so it follows any size. Main thread only.
/// </summary>
public partial class Hud : CanvasLayer
{
    private const float Margin = 16f;

    private readonly GameClient _client;
    private UnitFrame _player = null!;
    private UnitFrame _target = null!;
    private Minimap _minimap = null!;
    private Virindi.Ui.Map.WorldMapWindow _worldMap = null!;
    private ChatFrame _chat = null!;
    private ActionBar _actionBar = null!;
    private Func<string, bool>? _chatCommand;
    private LowHealthWarning _lowHealth = null!;
    private FloatingCombatText _combatText = null!;
    private AlertFrame _alerts = null!;
    private ZoneBanner _zoneBanner = null!;
    private WorldTooltip _worldTooltip = null!;
    private readonly PlaceTracker _places = new();
    private Vital _lastHealth;
    private long _lastXp;
    private double _xpPoll;

    public Hud(GameClient client) => _client = client;

    /// <summary>The player typed /logout: the world screen goes back to character select.</summary>
    public event Action? LogoutRequested;

    /// <summary>
    /// Opens the world map on a place, to the right of <paramref name="beside"/> or as far right
    /// as the screen allows; returns the map's left edge.
    /// </summary>
    public float ShowOnMap(float x, float y, string label, Rect2 beside)
    {
        _worldMap.ShowPlace(x, y, label);
        float room = _worldMap.GetViewportRect().Size.X - _worldMap.Size.X;
        float mapLeft = Math.Max(0, Math.Min(beside.End.X + 8, room));
        _worldMap.GlobalPosition = new Vector2(mapLeft, _worldMap.GlobalPosition.Y);
        return mapLeft;
    }

    /// <summary>A mark on the radar was clicked: target it.</summary>
    public event Action<uint>? RadarPicked;

    /// <summary>Your portrait was left-clicked: make yourself the target.</summary>
    public event Action? SelectSelfRequested;

    /// <summary>Your portrait was right-clicked: open your own inspection window.</summary>
    public event Action? InspectSelfRequested;

    /// <summary>The target frame's portrait was right-clicked: inspect the target.</summary>
    public event Action? InspectTargetRequested;

    /// <summary>The quest journal behind the quest log and tracker; set before the HUD enters the tree.</summary>
    public Virindi.Ui.Quests.QuestJournal? Journal { get; set; }

    /// <summary>The LifeTank macro; set before the HUD enters the tree.</summary>
    public Virindi.Automation.BotDriver? LifeTank { get; set; }

    /// <summary>The LifeTank window (K), when the macro is running in this client.</summary>
    public Virindi.Ui.LifeTank.LifeTankWindow? LifeTankWindow { get; private set; }
    public Virindi.Ui.MagTools.MagToolsWindow? MagToolsWindow { get; private set; }

    /// <summary>Asked before a line goes into the chat window (Mag-Tools' chat filter); true leaves it out of the window only.</summary>
    public Func<ChatLine, bool>? HideChatLine { get; set; }

    /// <summary>The quest log window (L).</summary>
    public Virindi.Ui.Quests.QuestLogWindow Quests { get; private set; } = null!;

    /// <summary>Tracked quests, under the minimap.</summary>
    public Virindi.Ui.Quests.QuestTracker QuestTracker { get; private set; } = null!;

    /// <summary>True while the chat input has focus, so the world should ignore keys.</summary>
    public bool IsTypingChat => (_chat?.IsTyping ?? false) || TypingElsewhere?.Invoke() == true || (IsInsideTree() && IsTextField(GetViewport().GuiGetFocusOwner()));

    /// <summary>A plugin's panel is being typed in.</summary>
    public Func<bool>? TypingElsewhere { get; set; }
    /// <summary>A plugin's chat panel stands in for the chat window.</summary>
    public Func<bool>? ChatReplaced { get; set; }

    /// <summary>A box being typed in (a book page, a guest's name, an amount): game keys belong to it.</summary>
    public static bool IsTextField(Control? focused) => focused is LineEdit line ? line.IsEditing() : focused is TextEdit { Editable: true };

    /// <summary>The bag bar (side packs and backpack), once the HUD is in the tree; the inventory UI feeds it.</summary>
    public BagBar? Bags { get; private set; }

    /// <summary>Where the quick bar goes (bottom-right, under the bags); the world screen puts one in.</summary>
    public Control? QuickBarHost { get; private set; }

    // Standalone HUD previews need all controls immediately. The world drives Build over several frames.
    internal bool Staged { get; set; }

    public override void _Ready()
    {
        if (!Staged) foreach (var _ in Build()) { }
    }

    internal IEnumerable<string> Build()
    {
        var root = new Control { Theme = Palette.CreateTheme(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        // Behind every frame: the low-health glow, floating combat text, the place banner and the alert lines.
        root.AddChild(_lowHealth = new LowHealthWarning());
        root.AddChild(_combatText = new FloatingCombatText());
        _zoneBanner = new ZoneBanner();
        Pin(root, _zoneBanner, 0.5f, 0.26f, Control.GrowDirection.Both, Control.GrowDirection.End, Vector2.Zero);
        Pin(root, new FpsCounter { Where = () => _client.Player?.Position is { } p ? $"cell {p.Cell:X8}, {_client.Objects.Count} objects known" : "" }, 0.5f, 0, Control.GrowDirection.Both, Control.GrowDirection.End, new Vector2(0, 4));
        _alerts = new AlertFrame();
        Pin(root, _alerts, 0.5f, 0, Control.GrowDirection.Both, Control.GrowDirection.End, new Vector2(0, 118));

        yield return "- HUD alerts";
        _player = new UnitFrame(270, Palette.Health, Palette.Stamina, Palette.Mana);
        // Your portrait: a left click selects you, a right click opens your inspection.
        _player.PortraitClicked += button => (button == MouseButton.Left ? SelectSelfRequested : InspectSelfRequested)?.Invoke();
        Pin(root, _player, 0, 0, Control.GrowDirection.End, Control.GrowDirection.End, new Vector2(Margin, Margin));

        _target = new UnitFrame(240, Palette.Health) { Visible = false };
        _target.PortraitClicked += button => { if (button == MouseButton.Right) InspectTargetRequested?.Invoke(); };
        _tradeButton = _target.AddButton("Trade", "Ask this player to trade (you both need to be out of combat mode)", TradeWithTarget);
        Pin(root, _target, 0, 0, Control.GrowDirection.End, Control.GrowDirection.End, new Vector2(Margin + 270 + 12, Margin));

        yield return "- HUD portraits";
        _minimap = new Minimap();
        _minimap.Picked += guid => RadarPicked?.Invoke(guid);
        Pin(root, _minimap, 1, 0, Control.GrowDirection.Begin, Control.GrowDirection.End, new Vector2(-Margin, Margin));

        // Buffs and debuffs, WoW-style, filling leftwards from just left of the minimap.
        Buffs = new BuffBar(_client.Enchantments) { Spells = _buffSpells };
        Pin(root, Buffs, 1, 0, Control.GrowDirection.Begin, Control.GrowDirection.End, new Vector2(-Margin - 200, Margin));

        // The experience bar runs along the bottom edge; everything at the bottom sits above it.
        Xp = new XpBar(_client.Character) { Rules = _xpRules };
        Xp.AnchorLeft = 0; Xp.AnchorRight = 1; Xp.AnchorTop = Xp.AnchorBottom = 1;
        Xp.OffsetLeft = 0; Xp.OffsetRight = 0; Xp.OffsetTop = -XpBar.BarHeight; Xp.OffsetBottom = 0;
        root.AddChild(Xp);
        const float bottom = Margin + XpBar.BarHeight;

        yield return "- HUD maps and vitals";
        _chat = new ChatFrame(_client) { Command = _chatCommand };
        _chat.Commands.LogoutRequested += () => LogoutRequested?.Invoke();
        Pin(root, _chat, 0, 1, Control.GrowDirection.End, Control.GrowDirection.Begin, new Vector2(Margin, -bottom));
        yield return "- HUD chat";
        // Fellowship frame under the player frame, friends window (O); names in both start a tell.
        // The player frame's height follows its bars (taller with the ACUI meters): sit just under it.
        float partyTop = Margin + _player.GetCombinedMinimumSize().Y + 8;
        (_, Social) = Virindi.Ui.Social.SocialFrames.Attach(root, _client, _chat, new Vector2(Margin, partyTop));
        Social.Target = () => _targetObject;

        yield return "- HUD social";
        // The jump bar: above the action and power bars, centred.
        JumpBar = new JumpBar();
        JumpBar.AnchorLeft = JumpBar.AnchorRight = 0.5f;
        JumpBar.AnchorTop = JumpBar.AnchorBottom = 1;
        JumpBar.OffsetLeft = -JumpBar.FrameSize.X / 2;
        JumpBar.OffsetTop = -bottom - 62 - 10 - 52 - 8 - JumpBar.FrameSize.Y;
        root.AddChild(JumpBar);

        _actionBar = new ActionBar { Visible = false }; // shown only in combat mode
        Pin(root, _actionBar, 0.5f, 1, Control.GrowDirection.Both, Control.GrowDirection.Begin, new Vector2(0, -bottom));

        // Bottom-right corner, bottom up: the window buttons, the quick bar (item shortcuts), then bags and foci.
        Menu = new MicroMenu();
        Menu.Handlers[GameAction.OpenMap] = ToggleWorldMap;
        Pin(root, Menu, 1, 1, Control.GrowDirection.Begin, Control.GrowDirection.Begin, new Vector2(-Margin, -bottom));
        float aboveMenu = bottom + MicroMenu.Height + 6;
        QuickBarHost = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        Pin(root, QuickBarHost, 1, 1, Control.GrowDirection.Begin, Control.GrowDirection.Begin, new Vector2(-Margin, -aboveMenu));
        Pin(root, Bags = new BagBar(), 1, 1, Control.GrowDirection.Begin, Control.GrowDirection.Begin,
            new Vector2(-Margin, -aboveMenu - Virindi.Ui.Inventory.QuickBar.Height - 6));

        yield return "- HUD bars";
        // Quest log (L) on the left like WoW's, and the tracker under the minimap.
        Quests = new Virindi.Ui.Quests.QuestLogWindow(Journal) { ShowOnMap = ShowOnMap };
        Pin(root, Quests, 0, 0.5f, Control.GrowDirection.End, Control.GrowDirection.Both, new Vector2(Margin + 300, 0));
        Menu.Handlers[GameAction.OpenQuests] = Quests.Toggle;
        QuestTracker = new Virindi.Ui.Quests.QuestTracker(Journal)
        {
            OpenQuest = name => { Quests.Select(name); Quests.Visible = true; },
            OpenContract = id => { Quests.SelectContract(id); Quests.Visible = true; },
        };
        Pin(root, QuestTracker, 1, 0, Control.GrowDirection.Begin, Control.GrowDirection.End, new Vector2(-Margin, Margin + _minimap.GetCombinedMinimumSize().Y + 10));

        yield return "- HUD quests";
        if (LifeTank is not null)
        {
            LifeTankWindow = new Virindi.Ui.LifeTank.LifeTankWindow(LifeTank);
            // The macro HUD panel, "/lt" in chat, and the safety log-out through the usual /logout path.
            Virindi.Ui.LifeTank.MacroHud.Attach(root, LifeTank, LifeTankWindow, _chat.Commands, OnChat, () => LogoutRequested?.Invoke(), () => _xpRules);
            Pin(root, LifeTankWindow, 0.5f, 0.5f, Control.GrowDirection.Both, Control.GrowDirection.Both, Vector2.Zero);
            Menu.Handlers[GameAction.OpenLifeTank] = LifeTankWindow.Toggle;
            yield return "- HUD LifeTank";
            MagToolsWindow = new Virindi.Ui.MagTools.MagToolsWindow(LifeTank);
            Pin(root, MagToolsWindow, 0.5f, 0.5f, Control.GrowDirection.Both, Control.GrowDirection.Both, Vector2.Zero);
            Menu.Handlers[GameAction.OpenMagTools] = MagToolsWindow.Toggle;
            Virindi.Ui.MagTools.MagToolsChat.Attach(root, this, LifeTank, _chat); // chat filter, logger folder, frame cap
            Virindi.Ui.MagTools.MagToolsHud.Attach(root, LifeTank); // mana left and damage per second, and the lifetime combat files
        }

        yield return "- HUD Mag-Tools";
        _worldMap = new Virindi.Ui.Map.WorldMapWindow { Visible = false, LifeTank = LifeTank }; // M toggles it
        Pin(root, _worldMap, 0.5f, 0.5f, Control.GrowDirection.Both, Control.GrowDirection.Both, Vector2.Zero);

        root.AddChild(_worldTooltip = new WorldTooltip()); // last: over every frame

        OnSheetChanged(_client.Sheet);
    }

    /// <summary>
    /// A chat line: into the chat frame, and also to the alert lines (errors, key notices) or
    /// floating combat text (spell damage, resists) when it is one of those.
    /// </summary>
    public void OnChat(ChatLine line)
    {
        if (HideChatLine?.Invoke(line) != true) _chat.Append(line);
        if (Alerts.Classify(line) is { } severity) _alerts.Push(line.Text, severity);
        if (CombatText.FromChat(line) is { } text) ShowCombat(text);
    }

    /// <summary>A blow was dealt, taken, evaded or resisted.</summary>
    public event Action? Fought;

    /// <summary>The player is in a dungeon, as the minimap has it.</summary>
    public bool InDungeon => _minimap.InDungeon;

    private void ShowCombat(CombatTextEvent text)
    {
        _combatText.Add(text);
        if (text.Style is CombatTextStyle.Damage or CombatTextStyle.DamageTaken or CombatTextStyle.Miss) Fought?.Invoke();
    }

    /// <summary>A melee or missile hit, evade or death: floating text (deaths flash as an alert). The chat line comes separately.</summary>
    public void OnCombatNotice(CombatNotice notice)
    {
        if (CombatText.From(notice) is { } text) ShowCombat(text);
        if (notice.Kind == CombatNoticeKind.YouDied) _alerts.Push(notice.Name, AlertSeverity.Error);
    }

    /// <summary>Shows a line in the alert frame (red error or yellow notice) without touching chat.</summary>
    /// <summary>The mouse-over card for things in the world; null lines hide it.</summary>
    public void ShowWorldTooltip(IReadOnlyList<AcClient.Core.World.Appraisal.HoverLine>? lines, Color nameColour, Vector2 mouse) =>
        _worldTooltip?.Show(lines, nameColour, mouse);

    public void Alert(string text, AlertSeverity severity = AlertSeverity.Error) => _alerts.Push(text, severity);

    /// <summary>
    /// Where target-side combat text rises: the screen point over the named creature (your
    /// target when null), or null when it isn't on screen. The world screen sets it.
    /// </summary>
    public Func<string?, Vector2?>? CombatTextTargetAnchor
    {
        get => _combatText?.TargetAnchor;
        set { if (_combatText is not null) _combatText.TargetAnchor = value; }
    }

    /// <summary>Where your own combat text rises (over your character); null keeps the spot below the screen centre.</summary>
    public Func<Vector2?>? CombatTextSelfAnchor
    {
        get => _combatText?.SelfAnchor;
        set { if (_combatText is not null) _combatText.SelfAnchor = value; }
    }

    /// <summary>Floating combat text, for anything else that wants to float a number.</summary>
    public FloatingCombatText? CombatTextFrame => _combatText;

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("HUD");
        if (ChatReplaced?.Invoke() is { } replaced && replaced == _chat.Visible) _chat.Visible = !replaced;
        // Experience earned floats up mid-screen (the sheet changes on the network thread, so poll it).
        if ((_xpPoll -= delta) > 0) return;
        _xpPoll = 0.25;
        WindowPlaces.FlushWhenStill();
        long xp;
        lock (_client.Character.SyncRoot) xp = _client.Character.TotalXp;
        if (CombatText.Experience(_lastXp, xp) is { } gained) _combatText.Add(gained);
        _lastXp = xp;
    }

    /// <summary>The experience bar at the bottom of the screen (its <see cref="XpBar.Rules"/> come from the dats).</summary>
    public XpBar? Xp { get; private set; }

    private AcClient.Core.World.Character.CharacterRules? _xpRules;
    private Virindi.Ui.Combat.SpellData? _buffSpells;

    /// <summary>The buff and debuff icons top-right, once the HUD is in the tree.</summary>
    public BuffBar? Buffs { get; private set; }

    /// <summary>Spell names and icons for the buff bar; may be set before the HUD is ready.</summary>
    public Virindi.Ui.Combat.SpellData? BuffSpells
    {
        get => _buffSpells;
        set { _buffSpells = value; if (Buffs is not null) Buffs.Spells = value; }
    }

    /// <summary>The experience table for the XP bar; may be set before the HUD is ready.</summary>
    public AcClient.Core.World.Character.CharacterRules? XpRules
    {
        get => _xpRules;
        set { _xpRules = value; if (Xp is not null) Xp.Rules = value; }
    }

    /// <summary>The chat frame (item links in it are wired by the world screen).</summary>
    public ChatFrame Chat => _chat;

    public void OnSheetChanged(CharacterSheet sheet)
    {
        _player.SetUnitName(sheet.Name);
        _player.SetBadge(sheet.Level > 0 ? sheet.Level.ToString() : "");
        // The maximums with the spells on the player (an Endurance buff raises stamina and health).
        var vitals = AcClient.Core.World.Combat.BuffedVitals.Of(sheet, _client.Enchantments);
        _player.SetBar(0, vitals[0]);
        _player.SetBar(1, vitals[1]);
        _player.SetBar(2, vitals[2]);
        var health = vitals[0];
        if (CombatText.Heal(_lastHealth, health) is { } heal) _combatText.Add(heal);
        _lastHealth = health;
        _lowHealth.SetHealth(health.Max == 0 ? 1f : health.Fraction);
    }

    private WorldObject? _targetObject;
    private Button _tradeButton = null!;

    /// <summary>The social window (O): friends, fellowship, allegiance, ignored.</summary>
    public Virindi.Ui.Social.SocialWindow Social { get; private set; } = null!;

    /// <summary>The jump bar (fed by the player controller).</summary>
    public JumpBar JumpBar { get; private set; } = null!;

    /// <summary>The window buttons in the bottom-right corner.</summary>
    public MicroMenu Menu { get; private set; } = null!;

    /// <summary>Shows the target's name with a placeholder health bar (AC only reports health on request), or hides the frame.</summary>
    public void SetTarget(WorldObject? target)
    {
        _minimap.Target = target?.Guid;
        _targetObject = target;
        _target.Visible = target is not null;
        if (target is null) return;
        // Reaction colour, portrait tag and (for things that can be hurt) a health bar.
        _target.ShowObject(target, fellow: _client.Social.Fellowship?.Find(target.Guid) is not null);
        _tradeButton.Visible = target.IsPlayer && target.Guid != _client.PlayerGuid;
    }

    /// <summary>Asks the selected player to trade (the Trade button and its keybind); the server opens the window for both.</summary>
    public void TradeWithTarget()
    {
        if (_targetObject is { IsPlayer: true } other && other.Guid != _client.PlayerGuid) _client.OpenTrade(other.Guid);
        else OnChat(new ChatLine(ChatMessageType.System, "", "Select another player to trade with."));
    }

    /// <summary>Puts the selected item's frame under the target's.</summary>
    public void AddSelectedItem(Control frame) =>
        Pin(_target.GetParent<Control>(), frame, 0, 0, Control.GrowDirection.End, Control.GrowDirection.End, new Vector2(Margin + 270 + 12, Margin + 70));

    /// <summary>Shows the target's level once an assess has revealed it.</summary>
    public void SetTargetLevel(int level) => _target.SetLevel(level);

    /// <summary>The line under the target's name: its state and what using it does ("Closed  -  R: Open").</summary>
    public void SetTargetHint(string text) => _target.SetHint(text);

    /// <summary>
    /// Handles client-side chat commands ("/usekey") before text goes to the server: return
    /// true when the line was handled.
    /// </summary>
    public Func<string, bool>? ChatCommand
    {
        get => _chatCommand;
        set
        {
            _chatCommand = value;
            if (_chat is not null) _chat.Command = value;
        }
    }

    /// <summary>The target's health as a fraction, from the server's answer to a health query.</summary>
    public void SetTargetHealth(float fraction) => _target.SetBarFraction(0, fraction);

    public void SetPlayerPosition(AcClient.Core.World.Position position)
    {
        _minimap.SetPlayerPosition(position);
        var global = position.Global;
        if (_places.Update(global.X, global.Y) is { } town)
            _zoneBanner.Announce(town.Name, town.Coordinates.ToString());
        _worldMap.SetPlayerPosition(position);
    }

    /// <summary>Shows or hides the world map window (WorldScreen calls it for the map key, the micro menu for its button).</summary>
    public void ToggleWorldMap() => _worldMap.Toggle();
    public bool WorldMapShown => _worldMap.Visible;
    /// <summary>Lets the map ask RynthNav for an arrow or a walk.</summary>
    public Func<string, bool>? MapNavigate { set => _worldMap.Navigate = value; }

    public void SetNearbyObjects(IReadOnlyCollection<WorldObject> objects) => 
        _minimap.SetObjects(objects, _client.PlayerGuid, _client.Social.Fellowship, _client.MonarchGuid);

    /// <summary>The action bar is only needed while fighting, so it shows in combat mode only.</summary>
    public void SetCombatMode(bool inCombat)
    {
        _actionBar.Visible = inCombat;
        _player.SetCombat(inCombat);
    }

    /// <summary>Puts a caption in action-bar slot <paramref name="index"/> (0..11).</summary>
    public void SetSlot(int index, string label) => _actionBar.SetSlot(index, label);

    /// <summary>The twelve-slot action bar (exists after _Ready), for the combat controller to fill and bind.</summary>
    public ActionBar ActionBar => _actionBar;

    /// <summary>
    /// Anchors <paramref name="frame"/> to one point of the window (0..1 on each axis), offset by
    /// <paramref name="offset"/> pixels, growing away from that point as its contents require.
    /// </summary>
    private static void Pin(Control root, Control frame, float anchorX, float anchorY,
        Control.GrowDirection growX, Control.GrowDirection growY, Vector2 offset)
    {
        frame.AnchorLeft = frame.AnchorRight = anchorX;
        frame.AnchorTop = frame.AnchorBottom = anchorY;
        frame.OffsetLeft = frame.OffsetRight = offset.X;
        frame.OffsetTop = frame.OffsetBottom = offset.Y;
        frame.GrowHorizontal = growX;
        frame.GrowVertical = growY;
        root.AddChild(frame);
    }
}
