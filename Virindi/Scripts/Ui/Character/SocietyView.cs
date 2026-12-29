using AcClient.Core.World.Character;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Character;

/// <summary>
/// The character panel's Society tab: which society, the rank and the way to the next one, the
/// commendation ribbons carried, and the five ranks with the standing and hand-in limit of each.
/// </summary>
public partial class SocietyView : VBoxContainer
{
    private readonly Label _name = Line(22, Acpp.Gold, true), _rank = Line(17, Acpp.Ink, true), _next = Line(15, Acpp.Ink),
        _ribbons = Line(15, Acpp.Ink), _limit = Line(14, Acpp.Muted), _none = Line(15, Acpp.Muted);
    private readonly AcppMeter _meter = new("meter_xp") { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _meterText = Acpp.Text("", 13, Acpp.Ink, true, align: HorizontalAlignment.Center, shadow: 1);
    private readonly VBoxContainer _member = new(), _ladder = new();
    private (Society? Society, int Ribbons)? _shown;

    public SocietyView()
    {
        AddThemeConstantOverride("separation", 10);
        _member.AddThemeConstantOverride("separation", 10);
        _ladder.AddThemeConstantOverride("separation", 6);
        _none.Text = "You are not in a society.\n\nThe Celestial Hand, the Eldrytch Web and the Radiant Blood are the three. A character can belong to only one, and joins by finishing its initiation quest.";
        AddChild(_none);
        AddChild(_member);

        var bar = new Control { CustomMinimumSize = new Vector2(0, 24), MouseFilter = MouseFilterEnum.Ignore };
        foreach (Control part in new Control[] { _meter, _meterText }) { part.SetAnchorsPreset(LayoutPreset.FullRect); bar.AddChild(part); }
        foreach (var part in new Control[] { _name, _rank, bar, _next, _ribbons, _limit, new HSeparator(), _ladder }) _member.AddChild(part);
    }

    /// <summary>Shows a membership (null: none) and how many commendation ribbons are carried.</summary>
    public void Show(Society? society, int ribbons)
    {
        if (_shown is { } was && was == (society, ribbons)) return;
        _shown = (society, ribbons);
        _none.Visible = society is null;
        _member.Visible = society is not null;
        if (society is null) return;

        _name.Text = society.Name;
        _rank.Text = society.Rank == SocietyRank.None ? "Not yet an Initiate" : society.Rank.ToString();
        _meter.Share = society.Progress;
        _meterText.Text = society.Next is null ? $"Standing {society.Standing:N0}" : $"Standing {society.Standing:N0} / {society.TestAt:N0}";
        _next.Text = society.Next switch
        {
            null => "You hold the highest rank.",
            SocietyRank.Initiate => "Finish the initiation quest to become an Initiate.",
            { } next when society.ToTest == 0 => $"Ready for the {next} advancement test.",
            { } next => $"{society.ToTest:N0} more ribbon{(society.ToTest == 1 ? "" : "s")} to hand in before the {next} advancement test.",
        };
        _next.AddThemeColorOverride("font_color", society.Next is > SocietyRank.Initiate && society.ToTest == 0 ? Acpp.Green : Acpp.Ink);
        _ribbons.Text = $"Commendation ribbons carried: {ribbons:N0}";
        _limit.Text = society.Rank == SocietyRank.Master ? "Masters trade every 50 ribbons for a token."
            : society.DailyRibbons > 0 ? $"You can hand in up to {society.DailyRibbons} ribbons every 20 hours." : "";
        _limit.Visible = _limit.Text != "";

        foreach (var child in _ladder.GetChildren()) { _ladder.RemoveChild(child); child.QueueFree(); }
        _ladder.AddChild(Row("Rank", "Standing", "Ribbons per 20 hours", Acpp.Gold, true));
        foreach (var (rank, from, _, daily) in Society.Ranks)
            _ladder.AddChild(Row(rank.ToString(), $"{from:N0}", daily > 0 ? $"{daily}" : "no limit",
                rank == society.Rank ? Acpp.Green : rank < society.Rank ? Acpp.Ink : Acpp.Muted, rank == society.Rank));
    }

    private static HBoxContainer Row(string rank, string standing, string daily, Color colour, bool bold)
    {
        var row = new HBoxContainer();
        foreach (string text in new[] { rank, standing, daily })
        {
            var cell = Acpp.Text(text, 15, colour, bold, align: HorizontalAlignment.Center);
            cell.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cell.CustomMinimumSize = new Vector2(150, 0);
            row.AddChild(cell);
        }
        return row;
    }

    private static Label Line(int size, Color colour, bool bold = false)
    {
        var label = Acpp.Text("", size, colour, bold, align: HorizontalAlignment.Center, shadow: 1);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.CustomMinimumSize = new Vector2(200, 0);
        return label;
    }
}
