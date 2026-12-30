using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Social;

/// <summary>
/// The fellowship frame under the player frame: the fellowship's name, then a row per member with
/// health, stamina and mana bars. Hidden when the player has no fellowship. As tall as its members,
/// up to <see cref="RowsShown"/> of them; a longer list scrolls. Click a name to start a tell. Follows <see cref="SocialState.FellowshipChanged"/>; builds on the main thread.
/// </summary>
public partial class PartyFrame : PanelContainer
{
    /// <summary>Members shown before the list scrolls.</summary>
    private const int RowsShown = 5;

    private readonly GameClient? _client;
    private readonly Label _title;
    private readonly ScrollContainer _scroll;
    private readonly VBoxContainer _rows;
    private bool _requestedUpdates;

    /// <summary>A member's name was clicked.</summary>
    public event Action<string>? TellRequested;

    public PartyFrame(GameClient? client, int width = 270)
    {
        _client = client;
        CustomMinimumSize = new Vector2(width, 0);
        Visible = false;
        AddThemeStyleboxOverride("panel", Palette.Box(Palette.PanelFill, Palette.PanelEdge, border: 2, radius: 6, margin: 8));

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 6);
        AddChild(stack);

        _title = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        _title.AddThemeFontSizeOverride("font_size", 13);
        _title.AddThemeColorOverride("font_color", ChatStyle.Fellowship);
        stack.AddChild(_title);

        _scroll = Acpp.Scroll();
        stack.AddChild(_scroll);

        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 6);
        _scroll.AddChild(_rows);
    }

    public override void _Ready()
    {
        if (_client is null) return;
        _client.Social.FellowshipChanged += OnFellowshipChanged;
        Display(_client.Social.Fellowship);
    }

    public override void _ExitTree()
    {
        if (_client is not null) _client.Social.FellowshipChanged -= OnFellowshipChanged;
    }

    // Network thread -> main thread.
    private void OnFellowshipChanged(Fellowship? fellowship) => Callable.From(() => Display(fellowship)).CallDeferred();

    /// <summary>Shows <paramref name="fellowship"/>, or hides the frame for none.</summary>
    public void Display(Fellowship? fellowship)
    {
        Visible = fellowship is { Members.Count: > 0 };
        foreach (var child in _rows.GetChildren())
        {
            // Out of the list now: a row only queued for freeing would still count in the frame's height.
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        if (fellowship is null)
        {
            _requestedUpdates = false;
            return;
        }
        if (!_requestedUpdates && _client is not null)
        {
            // Ask the server to keep the members' vitals coming while the frame is up.
            _requestedUpdates = true;
            try { _client.SendAction(s => ChatMessages.FellowshipUpdateRequest(s, panelOpen: true)); }
            catch (InvalidOperationException) { }
        }

        _title.Text = $"{fellowship.Name}  ({fellowship.Members.Count})";
        foreach (var fellow in fellowship.Members) _rows.AddChild(Row(fellow, fellow.Guid == fellowship.Leader));
        FitRows();
    }

    /// <summary>As tall as the members, or as the first <see cref="RowsShown"/> of them.</summary>
    private void FitRows()
    {
        int separation = _rows.GetThemeConstant("separation");
        float height = 0;
        for (int i = 0; i < Math.Min(_rows.GetChildCount(), RowsShown); i++)
            height += _rows.GetChild<Control>(i).GetCombinedMinimumSize().Y + (i > 0 ? separation : 0);
        _scroll.CustomMinimumSize = new Vector2(0, height);
        ResetSize();
    }

    private Control Row(Fellow fellow, bool leader)
    {
        var row = new VBoxContainer();
        row.AddThemeConstantOverride("separation", 1);

        var name = new Button
        {
            Text = (leader ? "* " : "") + fellow.Name + (fellow.Level > 0 ? $"  {fellow.Level}" : ""),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            FocusMode = FocusModeEnum.None,
            TooltipText = leader ? "Leader. Click to send a tell" : "Click to send a tell",
            CustomMinimumSize = new Vector2(0, 18),
        };
        name.AddThemeFontSizeOverride("font_size", 13);
        name.AddThemeColorOverride("font_color", leader ? Palette.Gold : Palette.Text);
        name.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        name.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
        name.AddThemeStyleboxOverride("pressed", new StyleBoxEmpty());
        name.Pressed += () => TellRequested?.Invoke(fellow.Name);
        row.AddChild(name);

        row.AddChild(Bar(Palette.Health, fellow.Health, 9));
        row.AddChild(Bar(Palette.Stamina, fellow.Stamina, 5));
        row.AddChild(Bar(Palette.Mana, fellow.Mana, 5));
        return row;
    }

    private static StatusBar Bar(Color colour, AcClient.Core.World.Vital vital, int height)
    {
        var bar = new StatusBar(colour, height);
        bar.SetValue(vital.Fraction, "");
        bar.TooltipText = $"{vital.Current} / {vital.Max}";
        return bar;
    }
}
