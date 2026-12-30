using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.MagTools;

/// <summary>
/// The Mag-Tools window (J): Mag-Tools' trackers and tools built into the client, one page per
/// feature group, the pages discovered from <see cref="MagToolsPage"/> subclasses.
/// </summary>
public partial class MagToolsWindow : MenuWindow
{
    private readonly List<MagToolsPage> _pages = new();
    private double _refreshIn;

    public MagToolsWindow(Automation.BotDriver driver) : base("Mag-Tools")
    {
        Visible = false;
        PageTabSides = 8;
        var types = typeof(MagToolsPage).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(MagToolsPage).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
        foreach (var page in types.Select(t => (MagToolsPage)Activator.CreateInstance(t)!).OrderBy(p => p.Order))
        {
            var area = AddPage(page.Title, page);
            page.Bind(driver, Content(area));
            _pages.Add(page);
        }
        void Rebuild()
        {
            foreach (var page in _pages) page.Rebuild();
            if (Visible) RefreshShown();
        }
        PageChanged += _ => { if (Visible) RefreshShown(); };
        VisibilityChanged += () => { if (Visible) RefreshShown(); };
        driver.Engine.Loaded += Rebuild;
        TreeExiting += () => driver.Engine.Loaded -= Rebuild;
    }

    public void Toggle() => Visible = !Visible;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.OpenMagTools) || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!Visible || (_refreshIn -= delta) > 0) return;
        RefreshShown();
    }

    private void RefreshShown()
    {
        _refreshIn = 0.25;
        if (CurrentPage >= 0 && CurrentPage < _pages.Count) _pages[CurrentPage].ShowNow();
    }
}
