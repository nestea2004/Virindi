using System.Globalization;
using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>How routes are walked (walls, doors, waypoints), and staying in one place or behind someone.</summary>
public partial class WalkingPage : LifeTankPage
{
    public override string Title => "Walking";
    public override string Tab => "Nav";
    public override int Order => 51;

    private NavModule _nav = null!;
    private StickNavModule _stick = null!;
    private FollowNavModule _follow = null!;
    private CheckBox _enableSticky = null!, _enableFollow = null!;
    private LineEdit _followName = null!;

    protected override void Build(Control content)
    {
        _nav = Engine.Module<NavModule>();
        _stick = Engine.Module<StickNavModule>();
        _follow = Engine.Module<FollowNavModule>();
        var (left, right) = BuffsUi.Columns(content);
        left.AddChild(MenuKit.Heading("On a route"));
        left.AddChild(Slider("Waypoint radius", 0.5, 10, 0.5, _nav.Settings.WaypointHitRadius, v => $"{v:0.0} m", v => _nav.Settings.WaypointHitRadius = (float)v));
        left.AddChild(Slider("Wait at each waypoint", 0, 30, 1, _nav.Settings.WaypointDelay, v => v == 0 ? "No" : $"{v:0} s", v => _nav.Settings.WaypointDelay = v));
        var round = MenuKit.Check("Walk round walls", _nav.Settings.UseNavMesh, on => { _nav.Settings.UseNavMesh = on; Changed(); });
        round.TooltipText = "When the straight way to a waypoint is blocked, or the walk gets stuck, find a way round: indoors (dungeons, buildings) "
            + "through the game's own rooms and doorways; outdoors on RynthNav's walking maps (its NavData tiles in Virindi's rynth/navdata folder). "
            + "Off: straight at each waypoint.";
        left.AddChild(round);
        left.AddChild(MenuKit.Check("Route before combat and loot", _nav.Settings.NavPriorityBoost,
            on => { _nav.Settings.NavPriorityBoost = on; Changed(); }));
        var doors = MenuKit.Check("Open doors on route", _nav.Settings.OpenDoors, on => { _nav.Settings.OpenDoors = on; Changed(); });
        doors.TooltipText = "Use closed, unlocked doors directly ahead on walking segments. Scripted waypoint actions keep control.";
        left.AddChild(doors);
        left.AddChild(Slider("Door range", 0.5, 10, 0.5, _nav.Settings.DoorOpenRange, v => $"{v:0.0} m", v => _nav.Settings.DoorOpenRange = v));

        right.AddChild(MenuKit.Heading("Sticky and follow"));
        var sticky = Row(right);
        sticky.AddChild(_enableSticky = MenuKit.Check("Sticky", _nav.Settings.EnableSticky, on =>
        {
            if (on && _stick.Anchor is null) _stick.SetSticky(Engine.Context); else if (on) _nav.SetEnableSticky(true); else _stick.SetStickyOff(Engine.Context);
            Changed(); Refresh();
        }));
        _enableSticky.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sticky.AddChild(MenuKit.Button("Set sticky here", () => { _stick.SetSticky(Engine.Context); Changed(); Refresh(); }, min: 150));
        var follow = Row(right);
        follow.AddChild(_enableFollow = MenuKit.Check("Follow", _nav.Settings.EnableFollow, on =>
        {
            if (on) _follow.SetFollow(Engine.Context, _followName.Text.Length > 0 ? _followName.Text : _nav.Settings.FollowName); else _follow.SetFollowOff(Engine.Context);
            Changed(); Refresh();
        }));
        follow.AddChild(_followName = MenuKit.Field("Player name", 0, 40));
        _followName.Text = _nav.Settings.FollowName;
        _followName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _followName.TextSubmitted += t => { _follow.SetFollow(Engine.Context, t); Changed(); Refresh(); };
        right.AddChild(MenuKit.Check("Follow even when there are monsters to fight", _nav.Settings.NoCombatFollow, on => { _nav.Settings.NoCombatFollow = on; Changed(); }));
        Refresh();
    }

    public override void Refresh()
    {
        _enableSticky.SetPressedNoSignal(_nav.Settings.EnableSticky);
        _enableFollow.SetPressedNoSignal(_nav.Settings.EnableFollow);
        if (!_followName.HasFocus() && _nav.Settings.EnableFollow) _followName.Text = _nav.Settings.FollowName;
    }

    private static HBoxContainer Row(Control parent)
    {
        var row = SocialPageKit.Row(8);
        parent.AddChild(row);
        return row;
    }

    private MenuSlider Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> set)
    {
        var slider = new MenuSlider(label, min, max, step, value, format);
        slider.Slider.ValueChanged += v => { set(v); Changed(); };
        return slider;
    }
}
