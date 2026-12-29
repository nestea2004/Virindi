using AcClient.Core.Automation.Nav;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// Travel, then hunt: a place for RynthNav's Go (portals, recalls, walking), the route to hunt on
/// once there, and Go and hunt / Stop, with how the trip stands. "/lt travel" does the same.
/// </summary>
public partial class TravelPage : LifeTankPage
{
    public override string Title => "Travel";
    public override string Tab => "Nav";
    public override int Order => 52;

    private TravelModule Travel => Engine.Module<TravelModule>();
    private LineEdit _place = null!;
    private MenuChoice _route = null!;
    private Label _status = null!, _rynth = null!;
    private Button _go = null!, _stop = null!;
    private List<string> _routes = new();

    protected override void Build(Control content)
    {
        var column = SocialPageKit.Column(content);
        column.AddChild(MenuKit.Heading("Travel, then hunt"));
        var about = MenuKit.Text("RynthNav takes you there (portals, recalls and walking), then the macro hunts. On the way it doesn't fight "
            + "or walk the route, though it still heals. If the trip ends anywhere else, the macro stops.", MenuKit.Muted);
        about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(about);

        var placeRow = SocialPageKit.Row();
        placeRow.AddChild(MenuKit.Text("Go to").Also(l => l.SizeFlagsHorizontal = SizeFlags.ExpandFill));
        placeRow.AddChild(_place = MenuKit.Field("A place, dungeon, town or coordinates", 480, 80));
        _place.Text = Travel.Settings.Place;
        _place.TextSubmitted += _ => GoAndHunt();
        column.AddChild(placeRow);

        _route = new MenuChoice("Then hunt on", [], 0, 480);
        _route.Drop.FitToLongestItem = false;
        _route.Drop.ItemSelected += i => { Travel.Settings.Route = (int)i <= 0 ? "" : _routes[(int)i - 1]; Changed(); };
        column.AddChild(_route);
        FillRoutes();

        var buttons = SocialPageKit.Row();
        buttons.AddChild(_go = MenuKit.Button("Go and hunt", GoAndHunt, min: 150));
        buttons.AddChild(_stop = MenuKit.Button("Stop the trip", () => { Travel.Cancel(Engine.Context, "asked to"); Refresh(); }, min: 150));
        column.AddChild(buttons);
        column.AddChild(_status = MenuKit.Text("", MenuKit.Gold));
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_rynth = MenuKit.Text("", MenuKit.Warning));

        column.AddChild(MenuKit.Heading("From chat or a meta"));
        var help = MenuKit.Text("/lt travel <place> then <route>   (\"then <route>\" can be left off)\n/lt travel stop   ·   /lt travel  (how it stands)\n"
            + "Where RynthNav goes by portal or recall is set in its own window (the bar's RynthNav button).", MenuKit.Muted);
        column.AddChild(help);
        Refresh();
    }

    /// <summary>"Keep the current route", the saved routes, then VirindiTank's.</summary>
    private void FillRoutes()
    {
        var saved = NavRouteFiles.List();
        var vtank = Engine.TryModule<NavModule>()?.VTankRouteNames() ?? [];
        _routes = saved.Concat(vtank.Where(v => !saved.Contains(v, StringComparer.OrdinalIgnoreCase))).ToList();
        var drop = _route.Drop;
        drop.Clear();
        drop.AddItem("Keep the current route");
        foreach (var name in saved) drop.AddItem(name);
        foreach (var name in _routes.Skip(saved.Count)) drop.AddItem(name + "  (VirindiTank)");
        int at = _routes.FindIndex(n => n.Equals(Travel.Settings.Route, StringComparison.OrdinalIgnoreCase));
        drop.Selected = at + 1;
    }

    private void GoAndHunt()
    {
        string? why = Travel.Start(Engine.Context, _place.Text, Travel.Settings.Route);
        if (why is not null) Driver.Host.Notify(why);
        Changed();
        Refresh();
    }

    public override void Refresh()
    {
        bool going = Travel.Trip != TravelModule.Phase.None;
        bool rynth = Driver.Host.Travel is { Available: true };
        _go.Disabled = going || !rynth;
        _stop.Disabled = !going;
        _status.Text = going ? $"Travelling to {Travel.Settings.Place}: {Travel.Line}" : Travel.Line.Length > 0 ? Travel.Line : "No trip under way.";
        _rynth.Text = rynth ? "" : "RynthNav isn't loaded (or doesn't answer), so there's no way to travel.";
    }

    public override void _Notification(int what)
    {
        // Routes may have been saved, or the folder changed, since: list them again when shown.
        if (what == NotificationVisibilityChanged && _route is not null && IsVisibleInTree()) FillRoutes();
    }
}
