using AcClient.Core.Automation;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The LifeTank macro window (K): an AC++ main-menu window with a tab per part of the macro. The
/// pages are discovered from <see cref="LifeTankPage"/> subclasses; pages that name the same
/// <see cref="LifeTankPage.Tab"/> share it, with a row of views at the top to pick between them.
/// Start, Pause and what the macro is doing stay in the title row, whichever page is shown.
/// </summary>
public partial class LifeTankWindow : MenuWindow
{
    private sealed record PageTab(List<LifeTankPage> Views, ViewStrip? Strip)
    {
        public int Current { get; set; }
    }

    private const int StripHeight = 40;
    private readonly BotEngine _engine;
    private readonly List<PageTab> _tabs = new();
    private readonly HBoxContainer _controls;
    private readonly Button _start, _pause;
    private readonly Label _state;
    private double _refreshIn;

    public LifeTankWindow(Automation.BotDriver driver) : base("LifeTank")
    {
        Visible = false;
        PageTabSides = 11;
        _engine = driver.Engine;

        _controls = new HBoxContainer { Position = new Vector2(150, 8), MouseFilter = MouseFilterEnum.Ignore };
        _controls.AddThemeConstantOverride("separation", 10);
        _controls.AddChild(_start = MenuKit.Button("Start", () => { if (_engine.Running) _engine.Stop(); else _engine.Start(); RefreshControls(); }, min: 84));
        _controls.AddChild(_pause = MenuKit.Button("Pause", () => { if (_engine.Paused) _engine.Resume(); else _engine.Pause(); RefreshControls(); }, min: 84, low: true));
        _controls.AddChild(_state = MenuKit.Text("", MenuKit.Muted, bold: true));
        AddChild(_controls);

        var types = typeof(LifeTankPage).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(LifeTankPage).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
        foreach (var tab in types.Select(t => (LifeTankPage)Activator.CreateInstance(t)!).OrderBy(p => p.Order).GroupBy(p => p.Tab))
        {
            var content = Content(AddPage(tab.Key));
            var views = tab.ToList();
            int index = _tabs.Count;
            var strip = views.Count > 1 ? new ViewStrip(views.Select(v => v.Title), i => ShowView(index, i)) : null;
            if (strip is not null) content.AddChild(strip);
            foreach (var page in views)
            {
                page.Name = page.Title.Replace(" ", "");
                page.MouseFilter = MouseFilterEnum.Pass;
                page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                if (strip is not null) page.OffsetTop = StripHeight;
                page.Visible = page == views[0];
                content.AddChild(page);
                page.Bind(driver);
            }
            _tabs.Add(new PageTab(views, strip));
        }
        // Another character's (or a named) profile replaces the settings the pages were built on.
        void Rebuild()
        {
            foreach (var page in Views) page.Rebuild();
            if (Visible) RefreshShown();
        }
        driver.Engine.Loaded += Rebuild;
        TreeExiting += () => driver.Engine.Loaded -= Rebuild;
        PageChanged += _ => { if (Visible) RefreshShown(); };
        VisibilityChanged += () => { if (Visible) RefreshShown(); };
        RefreshControls();
    }

    /// <summary>Every page, tab by tab.</summary>
    public IEnumerable<LifeTankPage> Views => _tabs.SelectMany(t => t.Views);

    public void Toggle() => Visible = !Visible;

    /// <summary>Shows a tab, or one of its views, by name. False when there is none.</summary>
    public bool Open(string name)
    {
        string wanted = name.Replace(" ", "");
        bool Is(string title) => title.Replace(" ", "").Equals(wanted, StringComparison.OrdinalIgnoreCase);
        for (int t = 0; t < _tabs.Count; t++)
        {
            int view = _tabs[t].Views.FindIndex(p => Is(p.Title));
            if (view < 0 && !Is(_tabs[t].Views[0].Tab)) continue;
            ShowPage(t);
            if (view >= 0) ShowView(t, view);
            return true;
        }
        return false;
    }

    private void ShowView(int tab, int view)
    {
        var t = _tabs[tab];
        t.Current = view;
        for (int i = 0; i < t.Views.Count; i++) t.Views[i].Visible = i == view;
        t.Strip?.Select(view);
        if (Visible) t.Views[view].ShowNow();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.OpenLifeTank) || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        _controls.Visible = ChromeShown;
        if (!Visible || (_refreshIn -= delta) > 0) return;
        RefreshShown();
    }

    private void RefreshShown()
    {
        _refreshIn = 0.25;
        RefreshControls();
        if (CurrentPage < 0 || CurrentPage >= _tabs.Count) return;
        var tab = _tabs[CurrentPage];
        tab.Views[tab.Current].ShowNow();
    }

    private void RefreshControls()
    {
        _start.Text = _engine.Running ? "Stop" : "Start";
        _pause.Text = _engine.Paused ? "Resume" : "Pause";
        _pause.Disabled = !_engine.Running;
        _state.Text = !_engine.Running ? "Stopped" : _engine.Paused ? "Paused" : _engine.State.ToString();
        _state.AddThemeColorOverride("font_color", !_engine.Running ? MenuKit.Muted : _engine.Paused ? MenuKit.Warning : MenuKit.Value);
    }

    /// <summary>The row of view names at the top of a tab: the shown one gold with a line under it.</summary>
    private partial class ViewStrip : HBoxContainer
    {
        private readonly List<Button> _buttons = new();

        public ViewStrip(IEnumerable<string> names, Action<int> chosen)
        {
            AddThemeConstantOverride("separation", 4);
            foreach (string name in names)
            {
                int index = _buttons.Count;
                var button = new Button { Text = name, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 28) };
                button.AddThemeFontSizeOverride("font_size", MenuKit.BodySize);
                button.Pressed += () => chosen(index);
                AddChild(button);
                _buttons.Add(button);
            }
            Select(0);
        }

        public void Select(int index)
        {
            for (int i = 0; i < _buttons.Count; i++)
            {
                bool on = i == index;
                foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
                    _buttons[i].AddThemeStyleboxOverride(state, new StyleBoxFlat
                    {
                        BgColor = on ? MenuKit.RowSelected : state.StartsWith("hover") ? MenuKit.RowHover : Colors.Transparent,
                        BorderColor = on ? MenuKit.TableHead : Colors.Transparent, BorderWidthBottom = 2,
                        ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 3, ContentMarginBottom = 3,
                        DrawCenter = state != "focus",
                    });
                _buttons[i].AddThemeColorOverride("font_color", on ? MenuKit.Gold : MenuKit.Muted);
                _buttons[i].AddThemeColorOverride("font_hover_color", MenuKit.Gold);
                _buttons[i].AddThemeColorOverride("font_pressed_color", MenuKit.Gold);
            }
        }
    }
}
