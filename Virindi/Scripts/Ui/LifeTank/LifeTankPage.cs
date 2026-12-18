using AcClient.Core.Automation;
using Godot;

namespace Virindi.Ui.LifeTank;

/// <summary>
/// One page (tab) of the LifeTank window. The window finds every concrete subclass by
/// reflection and adds it in <see cref="Order"/>, so a module's page is just a new file.
/// Build the page's controls in <see cref="Build"/>, inside <paramref name="content"/> (the page
/// area, 16 px in); use <see cref="Options.MenuKit"/> for controls.
/// </summary>
public abstract partial class LifeTankPage : Control
{
    /// <summary>The tab's label.</summary>
    public abstract string Title { get; }

    /// <summary>Tabs run left to right by this (Main 0, Macro 10, Combat 20, Buffs 30, Loot 40, Nav 50, Options 80, Log 90).</summary>
    public abstract int Order { get; }

    /// <summary>The engine the page shows and edits.</summary>
    protected BotEngine Engine { get; private set; } = null!;

    /// <summary>The driver, for saving after an edit.</summary>
    protected Automation.BotDriver Driver { get; private set; } = null!;

    private Control? _content;

    internal void Bind(Automation.BotDriver driver, Control content)
    {
        Driver = driver;
        Engine = driver.Engine;
        _content = content;
        Build(content);
    }

    /// <summary>Builds the page again from the current settings (after a profile was loaded).</summary>
    internal void Rebuild()
    {
        if (_content is null) return;
        foreach (var child in _content.GetChildren()) { _content.RemoveChild(child); child.QueueFree(); }
        Build(_content);
    }

    protected abstract void Build(Control content);

    /// <summary>Called about four times a second while the page is shown: refresh live values here.</summary>
    public virtual void Refresh() { }

    /// <summary>Saves the profile after a settings change.</summary>
    protected void Changed() => Driver.Save();
}
