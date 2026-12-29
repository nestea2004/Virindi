using AcClient.Core.Automation;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.LifeTank;

/// <summary>Controls shared by the Buffs and Vitals pages, and the spell table hand-over.</summary>
internal static class BuffsUi
{
    /// <summary>
    /// Gives the macro the spell table: the client has no dat access of its own, so the first
    /// page built hands over the one the combat windows use.
    /// </summary>
    public static void EnsureSpellTable(Automation.BotDriver driver)
    {
        if (driver.Host.BuffsSpells is not null) return;
        var root = (Godot.Engine.GetMainLoop() as SceneTree)?.Root;
        var main = root?.GetChildren().OfType<Main>().FirstOrDefault();
        if (main?.Dats is { } dats) driver.Host.BuffsSpells = Combat.SpellData.For(dats).Table;
    }

    /// <summary>Two scrolling columns side by side, filling the page; a left width of 0 makes them equal.</summary>
    public static (VBoxContainer Left, VBoxContainer Right) Columns(Control content, float leftWidth = 0)
    {
        var row = new HBoxContainer();
        row.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        row.AddThemeConstantOverride("separation", 24);
        content.AddChild(row);
        VBoxContainer Column(float width)
        {
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            if (width > 0) scroll.CustomMinimumSize = new Vector2(width, 0);
            else scroll.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(scroll);
            // Keep the values clear of the scroll bar.
            var margin = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            margin.AddThemeConstantOverride("margin_right", 14);
            scroll.AddChild(margin);
            var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", 6);
            margin.AddChild(box);
            return box;
        }
        return (Column(leftWidth), Column(0));
    }

    public static MenuSlider Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> changed, Action save)
    {
        var s = new MenuSlider(label, min, max, step, value, format);
        s.Slider.ValueChanged += v => { changed(v); save(); };
        return s;
    }

    public static MenuChoice Choice(string label, string[] items, int selected, Action<int> chosen, Action save, float width = 150)
    {
        var c = new MenuChoice(label, items, selected, width);
        c.Drop.FitToLongestItem = false; // a long choice may not push the column past the window
        c.Drop.ItemSelected += i => { chosen((int)i); save(); };
        return c;
    }

    /// <summary>Spell level choices; the last allows everything known, a server's own level IX spells too.</summary>
    public static readonly string[] Levels = ["I", "II", "III", "IV", "V", "VI", "VII", "Highest"];

    /// <summary>A spell level drop-down (1..7, 8 for the highest known).</summary>
    public static MenuChoice Level(string label, int level, Action<int> set, Action save) =>
        Choice(label, Levels, Math.Clamp(level, 1, 8) - 1, i => set(i + 1), save, 100);

    /// <summary>A labelled field holding a list of names, comma separated.</summary>
    public static Control NameList(string label, List<string> list, Action<List<string>> set, Action save, string placeholder = "names, comma separated")
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        box.AddChild(MenuKit.Text(label, MenuKit.Muted));
        var field = MenuKit.Field(placeholder);
        field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        field.Text = string.Join(", ", list);
        void Commit()
        {
            set(field.Text.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList());
            save();
        }
        field.TextSubmitted += _ => Commit();
        field.FocusExited += Commit;
        box.AddChild(field);
        return box;
    }

    public static string Percent(double v) => $"{v:0}%";
    public static string Minutes(double v) => $"{v:0} min";
    public static string Metres(double v) => $"{v:0} m";

    /// <summary>"12m 30s", "45s", "-" for none, "item" for a spell with no timer.</summary>
    public static string TimeLeft(double? seconds)
    {
        if (seconds is not { } s) return "-";
        if (double.IsInfinity(s)) return "item";
        if (s >= 3600) return $"{(int)(s / 3600)}h {(int)(s % 3600 / 60)}m";
        if (s >= 60) return $"{(int)(s / 60)}m {(int)(s % 60):00}s";
        return $"{(int)s}s";
    }
}
