using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// WoW-style floating combat text: damage you deal rises over the creature you hit, damage you
/// take, heals and evades over your own character, experience and gifts beside you on the other side. Crits start
/// big and settle; everything fades as it rises. Numbers that arrive together fan out sideways
/// instead of stacking. Fills the screen but never takes the mouse. Main thread only.
/// </summary>
public partial class FloatingCombatText : Control
{
    private const int MaxLive = 24;

    private static readonly Color DamageColour = new(1f, 1f, 1f);
    private static readonly Color CritColour = new(1f, 0.93f, 0.55f);
    private static readonly Color TakenColour = new(1f, 0.22f, 0.18f);
    private static readonly Color HealColour = new(0.35f, 1f, 0.35f);
    private static readonly Color MissColour = new(0.85f, 0.85f, 0.88f);
    private static readonly Color XpColour = new(0.78f, 0.58f, 1f);

    // Sideways fan (in text widths) for texts that would land on one still rising.
    private static readonly int[] Fan = { 0, -1, 1, -2, 2 };

    private sealed class Live
    {
        public required Label Label;
        public required Vector2 Start;
        public required float Rise;
        public required double Duration;
        public required bool Critical;
        public double Age;
    }

    private readonly List<Live> _live = new();
    private readonly Dictionary<CombatTextSide, (double At, int Count)> _recent = new();
    private double _clock;

    public FloatingCombatText()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    /// <summary>Screen point over the named creature (or your target when the name is null); null when it isn't on screen.</summary>
    public Func<string?, Vector2?>? TargetAnchor { get; set; }

    /// <summary>Screen point over your own character; null to use the default spot below the centre.</summary>
    public Func<Vector2?>? SelfAnchor { get; set; }

    public void Add(CombatTextEvent e)
    {
        var size = GetViewportRect().Size;
        Vector2 at = e.Side switch
        {
            CombatTextSide.Target => TargetAnchor?.Invoke(e.Other) ?? new Vector2(size.X * 0.5f, size.Y * 0.34f),
            CombatTextSide.Self => SelfAnchor?.Invoke() ?? new Vector2(size.X * 0.5f, size.Y * 0.56f),
            _ => (SelfAnchor?.Invoke() ?? new Vector2(size.X * 0.5f, size.Y * 0.56f)) + new Vector2(110, -30),
        };
        // Damage taken and heals sit to the left of you, gains (experience, gifts) to the right,
        // so neither covers your character.
        if (e.Side == CombatTextSide.Self) at.X -= 70;

        int fontSize = e.Style switch
        {
            CombatTextStyle.Experience or CombatTextStyle.Loot => 20,
            CombatTextStyle.Miss => 22,
            _ => e.Critical ? 38 : 26,
        };
        var label = new Label
        {
            Text = e.Text,
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", ColourFor(e));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", e.Critical ? 8 : 6);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.6f));
        label.AddThemeConstantOverride("shadow_offset_x", 2);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        AddChild(label);
        label.Size = label.GetCombinedMinimumSize();
        label.PivotOffset = label.Size / 2;
        at = FreeSpot(e.Side, at, label.Size * (e.Critical ? 1.3f : 1f));

        bool centre = e.Side == CombatTextSide.Centre;
        _live.Add(new Live
        {
            Label = label,
            Start = at - label.Size / 2,
            Rise = centre ? 40 : e.Critical ? 70 : 90,
            Duration = centre ? 2.6 : e.Critical ? 1.9 : 1.5,
            Critical = e.Critical,
        });
        Place(_live[^1]);
        while (_live.Count > MaxLive) Drop(0);
    }

    /// <summary>
    /// The nearest spot to <paramref name="at"/> (fanning sideways, then a row higher) where a
    /// text of this size doesn't cover one still on screen; when every spot is taken, the next
    /// one in turn, so a flurry still spreads out.
    /// </summary>
    private Vector2 FreeSpot(CombatTextSide side, Vector2 at, Vector2 size)
    {
        float stepX = size.X + 10, stepY = size.Y + 2;
        for (int row = 0; row < 2; row++)
            foreach (int k in Fan)
            {
                var spot = at + new Vector2(k * stepX, -row * stepY);
                var rect = new Rect2(spot - size / 2, size).Grow(2);
                if (!_live.Any(t => new Rect2(t.Label.Position, t.Label.Size * t.Label.Scale).Intersects(rect)))
                    return spot;
            }
        var (lastAt, count) = _recent.GetValueOrDefault(side);
        count = _clock - lastAt < 1.0 ? count + 1 : 0;
        _recent[side] = (_clock, count);
        return at + new Vector2(Fan[count % Fan.Length] * stepX, 0);
    }

    private static Color ColourFor(CombatTextEvent e) => e.Style switch
    {
        CombatTextStyle.DamageTaken => TakenColour,
        CombatTextStyle.Heal => HealColour,
        CombatTextStyle.Miss => MissColour,
        CombatTextStyle.Experience => XpColour,
        CombatTextStyle.Loot => Palette.Gold,
        _ when e.Critical => CritColour,
        _ => e.DamageType switch
        {
            DamageType.Fire => new Color(1f, 0.55f, 0.15f),
            DamageType.Cold => new Color(0.55f, 0.85f, 1f),
            DamageType.Acid => new Color(0.65f, 1f, 0.25f),
            DamageType.Electric => new Color(0.75f, 0.70f, 1f),
            DamageType.Nether => new Color(0.75f, 0.40f, 0.95f),
            _ => DamageColour,
        },
    };

    public override void _Process(double delta)
    {
        _clock += delta;
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var t = _live[i];
            t.Age += delta;
            if (t.Age >= t.Duration) Drop(i);
            else Place(t);
        }
    }

    private static void Place(Live t)
    {
        float k = (float)(t.Age / t.Duration);
        // A steady rise (so a later text never catches up with an earlier one); crits hold still for their pop first.
        float rise = t.Critical ? Mathf.Max(0, k - 0.15f) / 0.85f : k;
        t.Label.Position = t.Start + new Vector2(0, -t.Rise * rise);
        float pop = t.Critical ? 1f + 0.6f * Mathf.Max(0, 1 - (float)t.Age / 0.15f) : 1f;
        t.Label.Scale = new Vector2(pop, pop);
        t.Label.Modulate = new Color(1, 1, 1, k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f);
    }

    private void Drop(int index)
    {
        _live[index].Label.QueueFree();
        _live.RemoveAt(index);
    }
}
