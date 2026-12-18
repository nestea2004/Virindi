using AcClient.Core.World.Combat;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// WoW-style floating combat text in AC++'s Scrolling Combat Text look (ACUI layout
/// <c>combat_text/numbers</c>, standards/windows/combat_text.md): Quattrocento Bold, each face
/// shaded from a light top to a dark foot, a #140E08 edge 2 wide (3 on a critical hit) over a soft
/// shadow; damage 28 in gold, critical hits 42 from yellow to red with an orange glow, damage
/// taken 28 in red, <c>EVADE</c> and <c>RESIST</c> 15 in spaced capitals; each rises 60 over 1.2
/// seconds and fades over the last 0.4. Damage you deal rises over the creature you hit, damage
/// you take, heals and evades over your own character, experience and gifts beside you on the
/// other side (Virindi's own, as are the elements' colours on spell damage and the heal and
/// experience colours). Crits start big and settle. Numbers that arrive together fan out sideways
/// instead of stacking. Fills the screen but never takes the mouse. Main thread only.
/// </summary>
public partial class FloatingCombatText : Control
{
    private const int MaxLive = 48;

    /// <summary>A face's top and foot colours.</summary>
    private readonly record struct Shade(Color Top, Color Foot);

    private static readonly Shade DamageShade = new(new("#FFECAA"), new("#B08034"));
    private static readonly Shade CritShade = new(new("#FFD66E"), new("#D63E1E"));
    private static readonly Shade TakenShade = new(new("#FF826E"), new("#AA1E1A"));
    private static readonly Shade HealShade = new(new("#C8FFB4"), new("#3C9A32"));
    private static readonly Shade XpShade = new(new("#EAD8FF"), new("#8A5CD6"));
    private static readonly Color Edge = new("#140E08");
    private static readonly Color Shadow = new("#00000073");
    private static readonly Color CritGlow = new("#FF781E");

    /// <summary>The rise and its timing (standards/windows/combat_text.md).</summary>
    private const float RiseBy = 60;
    private const double RiseTime = 1.2, FadeTime = 0.4;

    /// <summary>
    /// Shades a label's face from top to foot; the edge, shadow and glow (drawn in other colours)
    /// stay as they are. The face is drawn white so it can be told apart.
    /// </summary>
    private const string ShadeCode = """
        shader_type canvas_item;
        uniform vec4 top_colour : source_color;
        uniform vec4 foot_colour : source_color;
        uniform float top_y;
        uniform float foot_y;
        varying float local_y;
        void vertex() { local_y = VERTEX.y; }
        void fragment() {
            vec4 c = COLOR;
            if (c.r > 0.97 && c.g > 0.97 && c.b > 0.97) {
                float t = clamp((local_y - top_y) / max(1.0, foot_y - top_y), 0.0, 1.0);
                c.rgb = mix(top_colour.rgb, foot_colour.rgb, t);
            }
            COLOR = texture(TEXTURE, UV) * c;
        }
        """;

    private static Shader? _shader;
    private static Font? _spaced;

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

        bool miss = e.Style == CombatTextStyle.Miss;
        int fontSize = e.Style switch
        {
            CombatTextStyle.Experience or CombatTextStyle.Loot => 20,
            CombatTextStyle.Miss => 15,
            _ => e.Critical ? 42 : 28,
        };
        var font = miss ? _spaced ??= new FontVariation { BaseFont = Palette.SerifBold, SpacingGlyph = 2 } : Palette.SerifBold;
        var label = new Label
        {
            Text = miss ? e.Text.ToUpperInvariant() : e.Text,
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", Colors.White); // shaded by the material
        label.AddThemeColorOverride("font_outline_color", Edge);
        label.AddThemeConstantOverride("outline_size", e.Critical ? 11 : 8); // as heavy as AC++'s: 3 px on a critical hit, else 2
        // Under the edge: a soft dark shadow 1 across and 2 down, or the critical hit's orange glow.
        label.AddThemeColorOverride("font_shadow_color", e.Critical ? CritGlow with { A = 0.45f } : Shadow);
        label.AddThemeConstantOverride("shadow_offset_x", e.Critical ? 0 : 1);
        label.AddThemeConstantOverride("shadow_offset_y", e.Critical ? 0 : 2);
        label.AddThemeConstantOverride("shadow_outline_size", e.Critical ? 14 : 4);
        var shade = ShadeFor(e);
        var material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = ShadeCode } };
        float ascent = font.GetAscent(fontSize);
        // The glyphs' top (cap and figure height, about 0.7 em) to their foot on the baseline.
        material.SetShaderParameter("top_colour", shade.Top);
        material.SetShaderParameter("foot_colour", shade.Foot);
        material.SetShaderParameter("top_y", ascent - 0.7f * fontSize);
        material.SetShaderParameter("foot_y", ascent);
        label.Material = material;
        AddChild(label);
        label.Size = label.GetCombinedMinimumSize();
        label.PivotOffset = label.Size / 2;
        at = FreeSpot(e.Side, at, label.Size * (e.Critical ? 1.3f : 1f));

        bool centre = e.Side == CombatTextSide.Centre;
        _live.Add(new Live
        {
            Label = label,
            Start = at - label.Size / 2,
            Rise = centre ? 40 : RiseBy,
            Duration = centre ? 2.6 : RiseTime,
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

    private static Shade ShadeFor(CombatTextEvent e) => e.Style switch
    {
        CombatTextStyle.DamageTaken => TakenShade,
        CombatTextStyle.Heal => HealShade,
        CombatTextStyle.Miss => DamageShade,
        CombatTextStyle.Experience => XpShade,
        CombatTextStyle.Loot => new Shade(Palette.Gold.Lightened(0.35f), Palette.Gold.Darkened(0.3f)),
        _ when e.Critical => CritShade,
        _ => e.DamageType switch
        {
            DamageType.Fire => Element(new Color(1f, 0.55f, 0.15f)),
            DamageType.Cold => Element(new Color(0.55f, 0.85f, 1f)),
            DamageType.Acid => Element(new Color(0.65f, 1f, 0.25f)),
            DamageType.Electric => Element(new Color(0.75f, 0.70f, 1f)),
            DamageType.Nether => Element(new Color(0.75f, 0.40f, 0.95f)),
            _ => DamageShade,
        },
    };

    /// <summary>An element's colour shaded as the gold is: lighter at the top, darker at the foot.</summary>
    private static Shade Element(Color colour) => new(colour.Lightened(0.45f), colour.Darkened(0.35f));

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
        // Fades over the last 0.4 seconds of a 1.2 second rise (the same share of a longer one).
        float fade = (float)(FadeTime / RiseTime);
        t.Label.Modulate = new Color(1, 1, 1, k < 1f - fade ? 1f : (1f - k) / fade);
    }

    private void Drop(int index)
    {
        _live[index].Label.QueueFree();
        _live.RemoveAt(index);
    }
}
