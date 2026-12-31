using AcClient.Core.Automation;
using AcClient.Core.Automation.Options;
using AcClient.Core.Messages;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// LifeTank's on-screen macro HUD (clsHUD's macro and stats HUDs): state, time running, kills,
/// experience earned, experience per hour, time to the next level and the next rebuff, in a
/// small panel that can be dragged anywhere (the place is saved in the profile). Shown while
/// "Show the macro HUD" is on (Options page, "/lt hud").
/// </summary>
public partial class MacroHud : PanelContainer
{
    private readonly Automation.BotDriver _driver;
    private readonly Label _state, _values;
    private bool _dragging;
    private Vector2 _grab;
    private double _refreshIn;

    public MacroHud(Automation.BotDriver driver)
    {
        _driver = driver;
        Name = "MacroHud";
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Move;
        TooltipText = "LifeTank: drag to move";
        // The Quick bar's look: ACUI's thin-border panel on the stone ground.
        AddThemeStyleboxOverride("panel", Hud.HudArt.ThinPanel(margin: 8));
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 2);
        AddChild(column);

        var title = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeConstantOverride("separation", 8);
        title.AddChild(MenuKit.Shadow(MenuKit.Text("LifeTank", MenuKit.Gold, bold: true, size: 14)));
        title.AddChild(_state = MenuKit.Shadow(MenuKit.Text("Off", MenuKit.Muted, bold: true, size: 14)));
        column.AddChild(title);

        var grid = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("separation", 10);
        var names = MenuKit.Shadow(MenuKit.Text(string.Join('\n', Rows), MenuKit.Muted, size: 13));
        names.VerticalAlignment = VerticalAlignment.Top;
        grid.AddChild(names);
        grid.AddChild(_values = MenuKit.Shadow(MenuKit.Text("", MenuKit.Ink, size: 13)));
        _values.VerticalAlignment = VerticalAlignment.Top;
        _values.CustomMinimumSize = new Vector2(110, 0);
        column.AddChild(grid);
    }

    private static readonly string[] Rows = { "Elapsed", "Kills", "Xp earned", "Xp/hour", "Last 5 min", "Level", "Next level in", "Next rebuff",
        "Corpses looted", "Til salvage", "Tapers/hour", "Arrows/hour" };

    private OptionsSettings? Settings => _driver.Engine.TryModule<OptionsModule>()?.Settings;

    /// <summary>
    /// Puts the HUD on <paramref name="root"/> and wires "/lt" to the chat, the log-out to
    /// <paramref name="logout"/> and the level table to <paramref name="xpRules"/>. Called once by the HUD.
    /// </summary>
    public static MacroHud Attach(Control root, Automation.BotDriver driver, LifeTankWindow window, Social.ChatCommands chat,
        Action<ChatLine> show, Action logout, Func<AcClient.Core.World.Character.CharacterRules?> xpRules)
    {
        var hud = new MacroHud(driver);
        root.AddChild(hud);
        var mini = MiniRemote.Attach(root, driver, window);
        root.AddChild(new MetaWindows(driver)); // the windows metas make
        driver.Host.SocialLogoutHandler = logout;
        driver.Host.SocialXpRules = xpRules;
        var commands = new MacroCommands(driver.Engine, text => show(new ChatLine(ChatMessageType.System, "", "[LifeTank] " + text)))
        {
            ToggleWindow = window.Toggle,
            ToggleHud = hud.Toggle,
            ToggleMini = mini.Toggle,
            Profiles = new ProfileStore(driver),
            SettingsChanged = driver.Save,
        };
        chat.LifeTankCommand = commands.Run;
        driver.Host.NavChatInput = chat.TryHandle; // route chat waypoints run like typed lines
        driver.Host.MetaChatInput = chat.TryHandle; // and so do a meta's chat lines
        driver.Host.ExprCommandHandler = chat.TryHandle; // and chatbox[...] in meta expressions
        return hud;
    }

    public void Toggle()
    {
        if (Settings is not { } s) return;
        s.EnableHUD = !s.EnableHUD;
        _driver.Save();
        Refresh();
    }

    public override void _Ready()
    {
        Position = FirstPlace;
        Refresh();
    }

    /// <summary>A character's profile was loaded (a new settings object): go where it was left.</summary>
    private void PlaceFrom(OptionsSettings s)
    {
        _placedFor = s;
        if (s is { MacroHudX: >= 0, MacroHudY: >= 0 }) Position = new Vector2(s.MacroHudX, s.MacroHudY);
    }

    private OptionsSettings? _placedFor;
    private static readonly Vector2 FirstPlace = new(16, 300);

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            _dragging = b.Pressed;
            _grab = b.Position;
            if (!b.Pressed && Settings is { } s)
            {
                s.MacroHudX = Position.X;
                s.MacroHudY = Position.Y;
                _driver.Save();
            }
            AcceptEvent();
        }
        else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
        {
            var parent = GetParentAreaSize();
            Position = (Position + m.Position - _grab).Clamp(Vector2.Zero, (parent - Size).Max(Vector2.Zero));
            AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.25;
        Refresh();
    }

    /// <summary>The loot rows (LifeTank's HUD "Items til Salvage", tapers and arrows per hour).</summary>
    private static string LootLines(BotEngine engine)
    {
        var loot = engine.TryModule<AcClient.Core.Automation.Loot.LootModule>();
        var salvage = engine.TryModule<AcClient.Core.Automation.Loot.SalvageModule>();
        var supplies = engine.TryModule<AcClient.Core.Automation.Loot.SupplyCounterModule>();
        return string.Join('\n',
            loot is null ? "?" : $"{loot.CorpsesLooted} ({loot.ItemsLooted} items)",
            loot is null || salvage is null ? "?" : salvage.Settings.EnableSalvage ? $"{loot.ItemsSinceSalvage}/{salvage.Settings.SalvagerFrequency}" : "Off",
            supplies is null ? "?" : $"{supplies.TapersHour:0} ({supplies.TapersCount})",
            supplies is null ? "?" : $"{supplies.ArrowsHour:0} ({supplies.ArrowsCount})");
    }

    private void Refresh()
    {
        var engine = _driver.Engine;
        if (Settings is { } settings && !ReferenceEquals(settings, _placedFor)) PlaceFrom(settings);
        // "Reset positions" (Options page) clears the saved place: go back to the first one now.
        else if (!_dragging && Settings is { MacroHudX: < 0 } && Position != FirstPlace) Position = FirstPlace;
        Visible = Settings?.EnableHUD ?? false;
        if (!Visible) return;
        _state.Text = !engine.Running ? "Off" : engine.Paused ? "Paused" : engine.State.ToString();
        _state.AddThemeColorOverride("font_color", !engine.Running ? MenuKit.Muted : engine.Paused ? MenuKit.Warning : MenuKit.Value);
        var stats = engine.TryModule<StatsModule>();
        TimeSpan? rebuff = engine.Modules.OfType<IRebuffTimer>().Select(r => r.NextRebuffIn).FirstOrDefault(t => t is not null);
        _values.Text = stats is null ? "" : string.Join('\n',
            MacroFormat.Time(stats.TimeRunning),
            stats.Kills.ToString(),
            MacroFormat.Xp(stats.XpEarned),
            MacroFormat.Xp(stats.XpPerHour),
            MacroFormat.Xp(stats.FiveMinXpPerHour),
            stats.Level > 0 ? stats.Level.ToString() : "?",
            stats.TimeUntilLevel is { } t ? MacroFormat.Time(t) : "Unknown",
            rebuff is { } r ? MacroFormat.Time(r) : "Unknown",
            LootLines(engine));
    }
}
