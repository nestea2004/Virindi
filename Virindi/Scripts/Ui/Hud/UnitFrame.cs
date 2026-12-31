using Godot;
using AcClient.Core.World;

namespace Virindi.Ui.Hud;

/// <summary>
/// A WoW-style unit frame dressed as AC++'s vitals and target window (ACUI layouts): the thin
/// border on a black ground, the player's three vital bars end to end at the vitals' bar height
/// with their numbers in bold, the target's name line and 157 by 11 meter. A round portrait (level or tag inside, a small level disc, a crossed-swords
/// mark in combat) beside a name bar and a stack of bars. The player frame uses three vitals; the
/// target frame a single health bar and a name bar tinted by <see cref="FrameReaction"/>. Bar text
/// follows <see cref="GameSettings.BarText"/> unless <see cref="TextMode"/> overrides it, and a frame
/// built with three vitals pulses red below a quarter health while <see cref="GameSettings.LowHealthWarning"/>
/// is on. Main thread only.
/// </summary>
public partial class UnitFrame : PanelContainer
{
    /// <summary>Health fraction below which the low-health pulse runs.</summary>
    public const float LowHealth = 0.25f;

    private static readonly Color Warning = new(0.95f, 0.12f, 0.08f);

    /// <summary>The player's vital bars' height: the vitals window's default (layouts/windows/vitals), bars end to end with no gap.</summary>
    public const int BarHeight = 17;

    /// <summary>The target's meter: the target window's 157 by 11 (layouts/windows/target_window).</summary>
    public static readonly Vector2 TargetMeter = new(157, 11);

    /// <summary>The name line: 16 high, bold 12 (the target window's name line).</summary>
    private const int NameLine = 16, NameSize = 12;

    private readonly Label _name;
    private readonly PanelContainer _nameBar;
    private readonly StyleBoxFlat _nameBox;
    private readonly FramePortrait _portrait;
    private readonly StatusBar[] _bars;
    private readonly BarState[] _states;
    private readonly VBoxContainer _stack;
    private readonly HBoxContainer _row;
    private readonly bool _vitals;
    /// <summary>The low-health glow, drawn over the frame's edge while it pulses.</summary>
    private readonly StyleBoxFlat _pulse;
    private float _beat;
    private Label? _hint;
    private bool _pulsing;
    private BarTextSetting? _textMode;

    public UnitFrame(int width, params Color[] barColors)
    {
        CustomMinimumSize = new Vector2(width, 0);
        _vitals = barColors.Length >= 3;
        // AC++'s vitals and target window: the thin border, a black ground; the bars run to the border's line on the right.
        AddThemeStyleboxOverride("panel", WindowArt.WindowBox(WindowArt.VitalsGround, left: 4, top: 4, right: _vitals ? 2 : 4, bottom: 3));
        _pulse = new StyleBoxFlat { BgColor = Colors.Transparent, BorderColor = Warning, DrawCenter = false };
        _pulse.SetBorderWidthAll(2);
        _pulse.SetCornerRadiusAll(3);

        var row = _row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        AddChild(row);

        _portrait = new FramePortrait { CustomMinimumSize = new Vector2(56, 56), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddChild(_portrait);
        _portrait.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click && _portraitClicked is not null)
            {
                _portraitClicked(click.ButtonIndex);
                _portrait.AcceptEvent();
            }
        };

        // The player's bars fill the frame's width; the target's name line and meter are the target window's 157.
        var stack = _stack = new VBoxContainer
        {
            SizeFlagsHorizontal = _vitals ? SizeFlags.ExpandFill : SizeFlags.ShrinkCenter | SizeFlags.Expand,
            Alignment = BoxContainer.AlignmentMode.Center,
            CustomMinimumSize = _vitals ? Vector2.Zero : new Vector2(TargetMeter.X, 0),
        };
        stack.AddThemeConstantOverride("separation", 0);
        row.AddChild(stack);

        // The name sits on a strip that the target frame tints by reaction; clear for the player.
        _nameBox = new StyleBoxFlat { BgColor = Colors.Transparent, BorderColor = Colors.Transparent, ContentMarginLeft = 4, ContentMarginRight = 4 };
        _nameBox.SetCornerRadiusAll(2);
        _nameBox.SetBorderWidthAll(1);
        _nameBar = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        _nameBar.AddThemeStyleboxOverride("panel", _nameBox);
        stack.AddChild(_nameBar);

        // The target window's name: bold 12 on a 16 line, #F9F9F3 with a 1 px black shadow below, cut with an ellipsis.
        _name = new Label
        {
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, NameLine),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = _vitals ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        };
        _name.AddThemeFontOverride("font", Palette.SerifBold);
        _name.AddThemeFontSizeOverride("font_size", NameSize);
        _name.AddThemeColorOverride("font_color", HudArt.Gold);
        _name.AddThemeColorOverride("font_shadow_color", Colors.Black);
        _name.AddThemeConstantOverride("shadow_offset_x", 0);
        _name.AddThemeConstantOverride("shadow_offset_y", 1);
        _name.AddThemeConstantOverride("shadow_outline_size", 0);
        _name.AddThemeConstantOverride("outline_size", 0);
        _nameBar.AddChild(_name);

        _bars = new StatusBar[barColors.Length];
        _states = new BarState[barColors.Length];
        for (int i = 0; i < barColors.Length; i++)
        {
            _bars[i] = _vitals
                ? new StatusBar(barColors[i], BarHeight, StatusBar.BarLook.Vital)
                : new StatusBar(barColors[i], (int)TargetMeter.Y, StatusBar.BarLook.Toolbar) { CustomMinimumSize = TargetMeter };
            _states[i] = new BarState(0f, 0, 0, "");
            stack.AddChild(_bars[i]);
        }
        PulseOnLowHealth = _vitals;
    }

    /// <summary>The bar text style for this frame; null (the default) follows <see cref="GameSettings.BarText"/>.</summary>
    public BarTextSetting? TextMode
    {
        get => _textMode;
        set { _textMode = value; RefreshText(); }
    }

    /// <summary>Whether a low health bar 0 makes the frame pulse (on by default for frames with three vitals).</summary>
    public bool PulseOnLowHealth { get; set; }

    /// <summary>The reaction last given to <see cref="SetReaction"/>, if any.</summary>
    public FrameReaction? Reaction { get; private set; }

    private BarTextSetting EffectiveText => _textMode ?? GameSettings.Current.BarText;

    public override void _EnterTree() => GameSettings.Changed += OnSettingChanged;

    public override void _ExitTree() => GameSettings.Changed -= OnSettingChanged;

    private void OnSettingChanged(string name)
    {
        if (name is nameof(GameSettings.BarText) or "*") RefreshText();
    }

    public void SetUnitName(string name) => _name.Text = name;

    /// <summary>The text in the round portrait (the level for the player, a tag such as "NPC" for a target).</summary>
    /// <summary>A left or right click on the portrait; while anything listens the portrait takes the mouse.</summary>
    public event Action<MouseButton>? PortraitClicked
    {
        add { _portraitClicked += value; _portrait.MouseFilter = MouseFilterEnum.Stop; }
        remove { _portraitClicked -= value; }
    }
    private Action<MouseButton>? _portraitClicked;

    public void SetBadge(string text) => _portrait.Badge = text;

    /// <summary>The small level disc on the portrait's lower edge; 0 hides it (a target's level is known only once assessed).</summary>
    public void SetLevel(int level) => _portrait.Level = level;

    /// <summary>Marks the portrait with crossed swords and a red ring while in combat mode.</summary>
    public void SetCombat(bool inCombat) => _portrait.InCombat = inCombat;

    /// <summary>Tints the name bar and portrait ring by how the unit relates to the player; null clears it.</summary>
    public void SetReaction(FrameReaction? reaction)
    {
        Reaction = reaction;
        if (reaction is { } r)
        {
            var colour = FrameReactions.ColourOf(r);
            _nameBox.BgColor = new Color(colour.Darkened(0.15f), 0.9f);
            _nameBox.BorderColor = colour.Darkened(0.55f);
            _name.AddThemeColorOverride("font_color", r == FrameReaction.Object ? HudArt.Ink : WindowArt.Ink);
            _portrait.Ring = r == FrameReaction.Object ? Palette.PanelEdgeBright : colour.Lightened(0.2f);
        }
        else
        {
            _nameBox.BgColor = Colors.Transparent;
            _nameBox.BorderColor = Colors.Transparent;
            _name.AddThemeColorOverride("font_color", HudArt.Gold);
            _portrait.Ring = Palette.PanelEdgeBright;
        }
    }

    /// <summary>
    /// Fills the frame for a selected object: name, reaction tint, a portrait tag, and a health bar
    /// only for things that can be hurt (monsters and players; not NPCs, vendors, doors or items). Health stays unknown (full, no text)
    /// until <see cref="SetBarFraction"/> brings the server's answer.
    /// </summary>
    /// <param name="fellow">True when the target is in the player's fellowship (tints it green).</param>
    /// <summary>A small button at the frame's right (the target frame's Trade); starts hidden.</summary>
    public Button AddButton(string text, string tooltip, Action pressed)
    {
        var button = Virindi.Ui.Inventory.PackArt.RedButton(text, new Vector2(58, 26));
        button.TooltipText = tooltip;
        button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        button.FocusMode = FocusModeEnum.None;
        button.Visible = false;
        button.Pressed += pressed;
        _row.AddChild(button);
        return button;
    }

    public void ShowObject(WorldObject target, bool fellow = false)
    {
        var reaction = FrameReactions.Of(target, fellow);
        // A stack on the ground says how many.
        SetUnitName(target.Details.StackSize is > 1 and var many ? $"{target.Name} ({many:N0})" : target.Name);
        SetReaction(reaction);
        SetBadge(FrameReactions.BadgeOf(reaction));
        SetLevel(0);
        if (_bars.Length > 0)
        {
            SetBarUnknown(0, "");
            // Health for anything that can be hurt; NPCs and vendors cannot, so they show none.
            SetBarVisible(0, reaction is FrameReaction.Hostile or FrameReaction.Player or FrameReaction.PlayerKiller or FrameReaction.Friendly);
        }
        SetHint("");
    }

    /// <summary>Shows a vital as a fill and text in the chosen style ("cur / max", percent, both or none).</summary>
    public void SetBar(int index, Vital vital)
    {
        _states[index] = new BarState(vital.Fraction, vital.Current, vital.Max, null);
        Refresh(index);
    }

    /// <summary>Shows a bar known only as a fraction (a target's health): the fill and a percentage.</summary>
    public void SetBarFraction(int index, float fraction)
    {
        _states[index] = new BarState(Math.Clamp(fraction, 0f, 1f), 0, 0, null);
        Refresh(index);
    }

    /// <summary>Shows a bar with no known value: full, with the given caption.</summary>
    public void SetBarUnknown(int index, string caption)
    {
        _states[index] = new BarState(1f, 0, 0, caption);
        Refresh(index);
    }

    /// <summary>Shows or hides a bar (the target frame hides health for doors and other things without it).</summary>
    public void SetBarVisible(int index, bool visible) => _bars[index].Visible = visible;

    /// <summary>A small line under the bars (e.g. "Closed  -  R: Open"); empty hides it.</summary>
    public void SetHint(string text)
    {
        if (_hint is null)
        {
            if (text == "") return;
            _hint = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
            _hint.AddThemeFontOverride("font", Palette.Serif);
            _hint.AddThemeFontSizeOverride("font_size", 12);
            _hint.AddThemeColorOverride("font_color", HudArt.InkMuted.Lightened(0.25f));
            _stack.AddChild(_hint);
        }
        _hint.Text = text;
        _hint.Visible = text != "";
    }

    /// <summary>The text a bar shows for a value in a style. Fraction-only bars (max 0) can only show a percentage.</summary>
    public static string FormatBar(BarTextSetting mode, float fraction, uint current, uint max)
    {
        if (mode == BarTextSetting.None) return "";
        string percent = $"{Mathf.Round(Math.Clamp(fraction, 0f, 1f) * 100f):0}%";
        if (max == 0) return percent;
        return mode switch
        {
            BarTextSetting.Percent => percent,
            BarTextSetting.Both => $"{current}/{max} ({percent})",
            _ => $"{current}/{max}", // as the vitals show it: 690/690
        };
    }

    private void RefreshText()
    {
        for (int i = 0; i < _bars.Length; i++) Refresh(i);
    }

    private void Refresh(int index)
    {
        var s = _states[index];
        string text = s.Caption ?? FormatBar(EffectiveText, s.Fraction, s.Current, s.Max);
        _bars[index].SetValue(s.Fraction, text);
    }

    public override void _Process(double delta)
    {
        bool low = PulseOnLowHealth && GameSettings.Current.LowHealthWarning && _bars.Length > 0
            && _states[0] is { Caption: null, Max: > 0 } health && health.Fraction < LowHealth;
        if (low)
        {
            // A heartbeat: about 1.4 beats a second, sharper as health falls.
            float t = (float)Time.GetTicksMsec() / 1000f;
            float beat = Mathf.Pow(Mathf.Abs(Mathf.Sin(t * Mathf.Pi * 1.4f)), 2f);
            _beat = beat;
            _bars[0].Flash = beat;
            _pulsing = true;
            QueueRedraw();
        }
        else if (_pulsing)
        {
            _beat = 0;
            _bars[0].Flash = 0;
            _pulsing = false;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (!_pulsing) return;
        // Over the frame's bevel: a red edge and glow that beat with the heart.
        var edge = new Rect2(Vector2.Zero, Size).Grow(1);
        int reach = 3 + (int)(6 * _beat);
        for (int i = reach; i >= 1; i--) // a soft glow outside the edge, fading outward
            DrawRect(edge.Grow(i), new Color(Warning, (0.10f + 0.22f * _beat) * (1f - i / (reach + 1f))), filled: false, width: 1.5f);
        _pulse.BorderColor = new Color(Warning, 0.45f + 0.55f * _beat);
        DrawStyleBox(_pulse, edge);
    }

    /// <summary>What a bar was last told: a vital (max &gt; 0), a fraction (max 0) or a fixed caption.</summary>
    private readonly record struct BarState(float Fraction, uint Current, uint Max, string? Caption);
}
