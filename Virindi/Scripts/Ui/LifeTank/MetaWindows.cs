using AcClient.Core.Automation.VTank.Meta;
using Godot;
using Virindi.Ui.Hud;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The windows metas make (VTank's Create View): each as a small panel with its title, buttons and
/// labels where the meta put them, enlarged a little to read well. Drag one anywhere: its place is
/// kept in the profile by its name. The x puts it away until the meta makes it again, or until
/// "Show windows" on the Meta page.
/// </summary>
public partial class MetaWindows : Control
{
    /// <summary>VTank's windows are drawn for its 8 point font.</summary>
    private const float Enlarge = 1.4f;

    private readonly Automation.BotDriver _driver;
    private readonly Dictionary<string, MetaWindow> _open = new(StringComparer.OrdinalIgnoreCase);
    private MetaViews? _views;
    private bool _dirty = true;

    private MetaModule? Meta => _driver.Engine.TryModule<MetaModule>();

    public MetaWindows(Automation.BotDriver driver)
    {
        _driver = driver;
        Name = "MetaWindows";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _ExitTree()
    {
        if (_views is not null) _views.Changed -= OnChanged;
        _views = null;
    }

    private void OnChanged() => _dirty = true;

    public override void _Process(double delta)
    {
        if (!ReferenceEquals(_views, Meta?.Views))
        {
            if (_views is not null) _views.Changed -= OnChanged;
            _views = Meta?.Views;
            if (_views is not null) _views.Changed += OnChanged;
            _dirty = true;
        }
        if (!_dirty) return;
        _dirty = false;
        Sync();
    }

    private void Sync()
    {
        var views = _views?.All.ToList() ?? [];
        foreach (var (name, window) in _open.ToList())
            if (views.All(v => !ReferenceEquals(v, window.View)))
            {
                window.QueueFree();
                _open.Remove(name);
            }
        foreach (var view in views)
        {
            if (!_open.TryGetValue(view.Name, out var window))
            {
                _open[view.Name] = window = new MetaWindow(view, this);
                AddChild(window);
                window.Position = Place(view.Name, _open.Count - 1);
            }
            window.Refresh();
        }
    }

    private Vector2 Place(string name, int nth) =>
        Meta?.Settings.WindowPlaces.TryGetValue(name, out var at) == true && at is [var x, var y]
            ? new Vector2(x, y) : new Vector2(470 + 30 * nth, 300 + 30 * nth); // beside the mini remote's first place

    private void Moved(MetaWindow window)
    {
        if (Meta is not { } meta) return;
        meta.Settings.WindowPlaces[window.View.Name] = [window.Position.X, window.Position.Y];
        _driver.Save();
    }

    private sealed partial class MetaWindow : PanelContainer
    {
        private readonly MetaWindows _owner;
        private readonly List<(MetaViewControl Control, Control Node)> _controls = [];
        private bool _dragging, _moved;
        private Vector2 _grab;

        public MetaView View { get; }

        public MetaWindow(MetaView view, MetaWindows owner)
        {
            View = view;
            _owner = owner;
            MouseFilter = MouseFilterEnum.Stop;
            AddThemeStyleboxOverride("panel", HudArt.ThinPanel(margin: 5));
            var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            column.AddThemeConstantOverride("separation", 2);
            AddChild(column);

            var title = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            var text = MenuKit.Shadow(MenuKit.Text(view.Title, HudArt.Gold, size: 13));
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.ClipText = true;
            text.TooltipText = $"{view.Title}: a window made by your meta. Drag to move.";
            text.MouseFilter = MouseFilterEnum.Pass;
            title.AddChild(text);
            var close = AcuiArt.CloseButton("Put away (Meta page, Show windows, brings it back)");
            close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            close.Pressed += () => owner._views?.Show(View, false);
            title.AddChild(close);
            column.AddChild(title);

            var body = new Control { CustomMinimumSize = new Vector2(view.Width, view.Height) * Enlarge, MouseFilter = MouseFilterEnum.Ignore };
            column.AddChild(body);
            foreach (var c in view.Controls)
            {
                Control node;
                if (c.Kind == MetaControlKind.Button)
                {
                    var button = new Button { FocusMode = FocusModeEnum.None, ClipText = true };
                    foreach (var (state, art) in new[] { ("normal", "button_grey"), ("hover", "button_grey_hover"), ("pressed", "button_grey_pressed"), ("hover_pressed", "button_grey_pressed") })
                        button.AddThemeStyleboxOverride(state, AcuiArt.Nine(art, 2, 0, 2, 0));
                    button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
                    button.AddThemeColorOverride("font_color", MenuKit.Ink);
                    button.AddThemeColorOverride("font_hover_color", HudArt.Gold);
                    button.TooltipText = c.State.Length > 0 ? $"Goes to the meta's state \"{c.State}\"" : "";
                    button.Pressed += () => owner.Meta?.Press(View, c);
                    node = button;
                }
                else node = new Label { ClipText = true, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
                node.AddThemeFontSizeOverride("font_size", Math.Clamp((int)(c.Height * Enlarge * 0.62f), 10, 15));
                node.Position = new Vector2(c.Left, c.Top) * Enlarge;
                node.CustomMinimumSize = node.Size = new Vector2(c.Width, c.Height) * Enlarge;
                body.AddChild(node);
                _controls.Add((c, node));
            }
        }

        public void Refresh()
        {
            Visible = View.Visible;
            foreach (var (c, node) in _controls)
            {
                node.Visible = c.Visible;
                if (node is Button b) b.Text = c.Text; else if (node is Label l) l.Text = c.Text;
            }
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
            {
                _dragging = b.Pressed;
                _grab = b.Position;
                if (b.Pressed) { _moved = false; MoveToFront(); }
                else if (_moved) _owner.Moved(this);
                AcceptEvent();
            }
            else if (e is InputEventMouseMotion m && _dragging && !GameSettings.Current.LockWindows)
            {
                _moved = true;
                Position = (Position + m.Position - _grab).Clamp(Vector2.Zero, (GetParentAreaSize() - Size).Max(Vector2.Zero));
                AcceptEvent();
            }
        }
    }
}
