using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// The LifeTank macro window (K): an AC++ main-menu window with one page per part of the
/// macro, the pages discovered from <see cref="LifeTankPage"/> subclasses.
/// </summary>
public partial class LifeTankWindow : MenuWindow
{
    private readonly List<LifeTankPage> _pages = new();
    private double _refreshIn;

    public LifeTankWindow(Automation.BotDriver driver) : base("LifeTank")
    {
        Visible = false;
        PageTabSides = 6; // thirteen pages: AC++'s 16 a side would run past the window
        var types = typeof(LifeTankPage).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(LifeTankPage).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null);
        foreach (var page in types.Select(t => (LifeTankPage)Activator.CreateInstance(t)!).OrderBy(p => p.Order))
        {
            var area = AddPage(page.Title, page);
            page.Bind(driver, Content(area));
            _pages.Add(page);
        }
        // Another character's (or a named) profile replaces the settings the pages were built on.
        void Rebuild() { foreach (var page in _pages) page.Rebuild(); }
        driver.Engine.Loaded += Rebuild;
        TreeExiting += () => driver.Engine.Loaded -= Rebuild;
    }

    public void Toggle() => Visible = !Visible;

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.OpenLifeTank) || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!Visible || (_refreshIn -= delta) > 0) return;
        _refreshIn = 0.25;
        if (CurrentPage >= 0 && CurrentPage < _pages.Count) _pages[CurrentPage].Refresh();
    }
}
