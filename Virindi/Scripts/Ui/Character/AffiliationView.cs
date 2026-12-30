using AcClient.Core.World;
using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Hud;

namespace Virindi.Ui.Character;

/// <summary>
/// Allegiance and fellowship at a glance, for the Character tab under the equipment: monarch,
/// patron, rank and vassals; fellowship members with level and health, the leader starred.
/// Polls the snapshots it is given (they are immutable records) and redraws when they change.
/// </summary>
public partial class AffiliationView : VBoxContainer
{
    private static readonly Color Online = new(0.45f, 0.85f, 0.45f);
    private static readonly Color Offline = new(0.45f, 0.45f, 0.45f);

    private readonly VBoxContainer _allegiance = new(), _fellowship = new();
    private readonly Label _allegianceTitle, _fellowshipTitle;
    private object? _shownAllegiance, _shownFellowship = "";

    public AffiliationView()
    {
        AddThemeConstantOverride("separation", 6);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        _allegianceTitle = Band(this, "Allegiance");
        _allegiance.AddThemeConstantOverride("separation", 2);
        AddChild(_allegiance);
        _fellowshipTitle = Band(this, "Fellowship");
        _fellowship.AddThemeConstantOverride("separation", 2);
        AddChild(_fellowship);
    }

    public Func<Allegiance>? Allegiance { get; set; }
    public Func<Fellowship?>? Fellowship { get; set; }
    /// <summary>The server's own count of the experience the player passed up, where it sends one.</summary>
    public Func<long?>? PassedUp { get; set; }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        var allegiance = Allegiance?.Invoke() ?? AcClient.Core.World.Social.Allegiance.None;
        if (!ReferenceEquals(allegiance, _shownAllegiance)) { _shownAllegiance = allegiance; ShowAllegiance(allegiance); }
        var fellowship = Fellowship?.Invoke();
        if (!ReferenceEquals(fellowship, _shownFellowship)) { _shownFellowship = fellowship; ShowFellowship(fellowship); }
    }

    private void ShowAllegiance(Allegiance a)
    {
        Clear(_allegiance);
        if (!a.IsMember)
        {
            _allegianceTitle.Text = "Allegiance";
            _allegiance.AddChild(Dim("Not sworn to a patron. Use /allegiance to swear."));
            return;
        }
        _allegianceTitle.Text = "Allegiance";
        _allegianceTitle.TooltipText = $"{a.TotalMembers:N0} members";
        if (a.HasName) _allegiance.AddChild(Field("Name", a.Name));
        bool patronIsMonarch = a.Patron is { } pm && pm.Guid == a.Monarch?.Guid;
        if (a.Monarch is { } monarch) _allegiance.AddChild(Person("Monarch", monarch, a.IsMonarch ? "you" : patronIsMonarch ? "your patron" : null));
        if (a.Patron is { } patron && !patronIsMonarch) _allegiance.AddChild(Person("Patron", patron));
        string summary = $"Rank {a.Rank} · {a.TotalMembers:N0} members";
        if (a.Followers > 0) summary += $" · {a.Followers:N0} below you";
        _allegiance.AddChild(Text(summary, Palette.TextDim, 12));
        if (a is { Patron: not null, IsMonarch: false, Self: { } self })
        {
            long? whole = PassedUp?.Invoke();
            var passed = Text($"Passed up {self.PassedUp(whole)} XP", Palette.TextDim, 12);
            passed.MouseFilter = MouseFilterEnum.Pass;
            passed.TooltipText = "Experience you have earned for those above you since you swore."
                + (self.XpTithed == uint.MaxValue && !(whole > self.XpTithed) ? "\nThe server has a higher count, but can't send more than this." : "");
            _allegiance.AddChild(passed);
        }
        if (a.Vassals.Count == 0) return;
        var line = new HFlowContainer();
        line.AddThemeConstantOverride("h_separation", 10);
        line.AddChild(Text("Vassals", Palette.Gold, 12));
        foreach (var v in a.Vassals.OrderByDescending(v => v.Online).ThenBy(v => v.Name))
        {
            var name = Text(v.Name, v.Online ? Online : Offline, 12);
            name.TooltipText = $"{v.Name}, level {v.Level}, rank {v.Rank}{(v.Online ? ", online" : "")}\n{v.PassedUp()} XP passed up";
            name.MouseFilter = MouseFilterEnum.Pass;
            line.AddChild(name);
        }
        _allegiance.AddChild(line);
    }

    private void ShowFellowship(Fellowship? f)
    {
        Clear(_fellowship);
        if (f is null)
        {
            _fellowshipTitle.Text = "Fellowship";
            _fellowship.AddChild(Dim("Not in a fellowship."));
            return;
        }
        _fellowshipTitle.Text = f.Name == "" ? "Fellowship" : f.Name;
        foreach (var m in f.Members)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var name = Text((m.Guid == f.Leader ? "★ " : "") + m.Name, m.Guid == f.Leader ? Palette.Gold : Palette.Text, 12);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.ClipText = true;
            row.AddChild(name);
            row.AddChild(Text(m.Level > 0 ? $"{m.Level}" : "", Palette.TextDim, 12));
            var health = new StatusBar(Palette.Health, 10) { CustomMinimumSize = new Vector2(90, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            health.SetValue(m.Health.Max == 0 ? 0 : m.Health.Current / (float)m.Health.Max, "");
            row.AddChild(health);
            row.TooltipText = $"{m.Name}, level {m.Level}\nHealth {m.Health.Current}/{m.Health.Max}  Stamina {m.Stamina.Current}/{m.Stamina.Max}  Mana {m.Mana.Current}/{m.Mana.Max}";
            _fellowship.AddChild(row);
        }
        string sharing = f.ShareXp ? f.EvenShare ? "Sharing XP evenly" : "Sharing XP by level" : "Not sharing XP";
        _fellowship.AddChild(Text($"{f.Members.Count} of 9 · {sharing}{(f.Locked ? " · locked" : f.Open ? " · open" : "")}", Palette.TextDim, 12));
    }

    private static Control Field(string role, string value)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var label = Text(role, Palette.Gold, 12);
        label.CustomMinimumSize = new Vector2(58, 0);
        row.AddChild(label);
        var text = Text(value, Palette.Text, 13);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.ClipText = true;
        row.AddChild(text);
        return row;
    }

    private static Control Person(string role, AllegianceMember m, string? note = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var label = Text(role, Palette.Gold, 12);
        label.CustomMinimumSize = new Vector2(58, 0);
        row.AddChild(label);
        var dot = Text("●", m.Online ? Online : Offline, 10);
        dot.TooltipText = m.Online ? "Online" : "Offline";
        dot.MouseFilter = MouseFilterEnum.Pass;
        row.AddChild(dot);
        var name = Text(m.Name, Palette.Text, 13);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.ClipText = true;
        row.AddChild(name);
        if (note is not null) row.AddChild(Text(note, Palette.TextDim, 11));
        row.AddChild(Text(m.Level > 0 ? $"Level {m.Level}" : "", Palette.TextDim, 12));
        row.TooltipText = $"{m.Name}: level {m.Level}, rank {m.Rank}, loyalty {m.Loyalty}, leadership {m.Leadership}";
        return row;
    }

    private static Label Band(Container parent, string text)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Pass, ClipText = true };
        label.HorizontalAlignment = HorizontalAlignment.Left;
        AcuiArt.HeadingLabel(label, 15);
        parent.AddChild(label);
        return label;
    }

    private static Label Dim(string text)
    {
        var label = Text(text, Palette.TextDim, 12);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    private static Label Text(string text, Color colour, int size)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); }
    }
}
