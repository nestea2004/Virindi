using AcClient.Core.Automation;
using Godot;

namespace Virindi.Ui.MagTools;

/// <summary>
/// One page (tab) of the Mag-Tools window (J). The window finds every concrete subclass by
/// reflection and adds it in <see cref="Order"/>, so a feature's page is just a new file.
/// Build the controls in <see cref="Build"/>, inside <paramref name="content"/>; use
/// <see cref="Options.MenuKit"/> for controls, as the LifeTank pages do.
/// </summary>
public abstract partial class MagToolsPage : Control
{
    /// <summary>The tab's label (keep it short: one word).</summary>
    public abstract string Title { get; }

    /// <summary>
    /// Tabs run left to right by this: Main 0, Combat 10, Mana 20, Inventory 30, Corpses 40,
    /// Players 50, Chat 60, Tools 70, Macros 80, Options 90.
    /// </summary>
    public abstract int Order { get; }

    protected BotEngine Engine { get; private set; } = null!;
    protected Automation.BotDriver Driver { get; private set; } = null!;
    protected AcClient.Core.Automation.IBotHost Host => Engine.Host;

    private Control _content = null!;
    private bool _stale = true;

    internal void Bind(Automation.BotDriver driver, Control content)
    {
        Driver = driver;
        Engine = driver.Engine;
        _content = content;
        Driver.Host.MagToolsDataFolder ??= MagToolsInventoryPage.DataFolder; // the trackers save there
        Attach();
    }

    /// <summary>The settings were replaced (a profile was loaded): the page is built again when it is next shown.</summary>
    internal void Rebuild() => _stale = true;

    /// <summary>Brings the page up to date as it is shown, building it if need be (as LifeTank's pages do).</summary>
    internal void ShowNow()
    {
        if (_stale)
        {
            _stale = false;
            foreach (var child in _content.GetChildren()) { _content.RemoveChild(child); child.QueueFree(); }
            Build(_content);
        }
        Refresh();
    }

    /// <summary>What Mag-Tools needs from the page whether or not it is ever opened. Once, before any <see cref="Build"/>.</summary>
    protected virtual void Attach() { }

    /// <summary>Makes the page's controls, when it is first shown and after a profile was loaded: nothing else belongs here.</summary>
    protected abstract void Build(Control content);

    /// <summary>Called about four times a second while the page is shown: refresh live values here.</summary>
    public virtual void Refresh() { }

    /// <summary>Saves the profile after a settings change.</summary>
    protected void Changed() => Driver.Save();
}
