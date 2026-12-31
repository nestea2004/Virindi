using AcClient.Core.Automation.MagTools.Combat;
using AcClient.Core.Automation.MagTools.Mana;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// Mag-Tools' small on-screen panel (after Mag-Tools by Mag-nus): how long until a worn item
/// runs out of mana, and damage per second given and taken. Shown when the Mana page's switch
/// is on; drag it anywhere. <see cref="Attach"/> also gives the combat tracker its lifetime files.
/// </summary>
public partial class MagToolsHud : PanelContainer
{
    private readonly Automation.BotDriver _driver;
    private readonly Label _mana, _dps;
    private double _refreshIn;
    private Vector2? _grab;

    private MagToolsHud(Automation.BotDriver driver)
    {
        _driver = driver;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", MenuKit.DarkListBox());
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + side, 10);
        foreach (var side in new[] { "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        AddChild(margin);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 2);
        margin.AddChild(column);
        column.AddChild(_mana = MenuKit.Text("", MenuKit.Value));
        column.AddChild(_dps = MenuKit.Text("", MenuKit.Muted));
        _mana.MouseFilter = _dps.MouseFilter = MouseFilterEnum.Ignore;
        TooltipText = "Mag-Tools: mana left on worn items, and damage per second given / taken. Drag to move.";
        WindowPlaces.Keep(this);
    }

    /// <summary>Puts the panel on <paramref name="root"/> and hooks up the lifetime combat totals. Called once by the HUD.</summary>
    public static MagToolsHud Attach(Control root, Automation.BotDriver driver)
    {
        if (driver.Engine.TryModule<CombatTrackerModule>() is { } combat)
        {
            combat.Store = new CombatBookFiles(ProjectSettings.GlobalizePath("user://magtools"));
            root.TreeExiting += combat.SaveLifetime;
        }
        var hud = new MagToolsHud(driver) { Visible = false };
        root.AddChild(hud);
        hud.SetAnchorsPreset(LayoutPreset.CenterTop);
        hud.Position = new Vector2(root.Size.X / 2 + 160, 12);
        return hud;
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b:
                _grab = b.Pressed ? b.Position : null;
                AcceptEvent();
                break;
            case InputEventMouseMotion m when _grab is { } grab && !GameSettings.Current.LockWindows:
                Position += m.Position - grab;
                WindowPlaces.Dragged(this);
                AcceptEvent();
                break;
        }
    }

    public override void _Process(double delta)
    {
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.5;
        var engine = _driver.Engine;
        var mana = engine.TryModule<ManaTrackerModule>();
        Visible = mana?.Settings is { Enabled: true, ShowHud: true };
        if (!Visible || mana is null) return;
        var left = mana.TimeLeft;
        _mana.Text = left is null ? "Mana: —" : "Mana: " + ManaTrackerModule.Format(left);
        _mana.AddThemeColorOverride("font_color", left is { } t && t < TimeSpan.FromMinutes(Math.Max(1, mana.Settings.WarnMinutes)) ? MenuKit.Warning : MenuKit.Value);
        if (engine.TryModule<CombatTrackerModule>() is { } combat)
            _dps.Text = $"DPS {combat.DamagePerSecond(true, engine.Context.Now):0} / {combat.DamagePerSecond(false, engine.Context.Now):0}";
    }
}
