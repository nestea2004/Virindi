using AcClient.Core.Automation;
using Godot;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// One page of the LifeTank window. The window finds every concrete subclass by
/// reflection and adds it in <see cref="Order"/>, so a module's page is just a new file.
/// Pages with the same <see cref="Tab"/> are views of that one tab. Build the controls in
/// <see cref="Build"/>; use <see cref="Options.MenuKit"/> for them. A setting has one place: put it on
/// the page it belongs to, not on several.
/// </summary>
public abstract partial class LifeTankPage : Control
{
    /// <summary>The page's own name: its view's label, or the tab's when it has the tab to itself.</summary>
    public abstract string Title { get; }

    /// <summary>The tab the page is on.</summary>
    public virtual string Tab => Title;

    /// <summary>Tabs run left to right by this (Main 0, Combat 20, Buffs 30, Vitals 35, Loot 40, Nav 50, Meta 55, Fellows 60, Profiles 85, Advanced 88, Log 90), and views within their tab.</summary>
    public abstract int Order { get; }

    /// <summary>The engine the page shows and edits.</summary>
    protected BotEngine Engine { get; private set; } = null!;

    /// <summary>The driver, for saving after an edit.</summary>
    protected Automation.BotDriver Driver { get; private set; } = null!;

    private bool _stale = true;

    internal void Bind(Automation.BotDriver driver)
    {
        Driver = driver;
        Engine = driver.Engine;
        Attach();
    }

    /// <summary>The settings were replaced (a profile was loaded): the page is built again when it is next shown.</summary>
    internal void Rebuild() => _stale = true;

    /// <summary>
    /// Brings the page up to date as it is shown, building it if need be. Pages wait for this: building all of
    /// them as the world opens, and again as the character's profile loads, held the game up for over a second.
    /// </summary>
    internal void ShowNow()
    {
        if (_stale)
        {
            _stale = false;
            foreach (var child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
            Build(this);
        }
        Refresh();
    }

    /// <summary>What the macro needs from the page whether or not it is ever opened. Once, before any <see cref="Build"/>.</summary>
    protected virtual void Attach() { }

    /// <summary>Makes the page's controls, when it is first shown and after a profile was loaded: nothing else belongs here.</summary>
    protected abstract void Build(Control content);

    /// <summary>Called about four times a second while the page is shown: refresh live values here.</summary>
    public virtual void Refresh() { }

    /// <summary>Saves the profile after a settings change.</summary>
    protected void Changed() => Driver.Save();

    /// <summary>A check box that keeps its setting.</summary>
    protected CheckBox Check(string text, bool on, Action<bool> set, string? tip = null)
    {
        var box = Options.MenuKit.Check(text, on, v => { set(v); Changed(); });
        if (tip is not null) box.TooltipText = tip;
        return box;
    }
}
