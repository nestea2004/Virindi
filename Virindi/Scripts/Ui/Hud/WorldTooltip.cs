using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The small WoW-style card that follows the mouse over things in the world: the name in its
/// reaction or quality colour, then a few short lines (level, kind, allegiance, health, value)
/// and a grey hint for what clicking does. Never takes the mouse. Main thread only.
/// </summary>
public partial class WorldTooltip : PanelContainer
{
    private const float CursorOffset = 20;
    private readonly VBoxContainer _lines = new();
    private IReadOnlyList<HoverLine>? _shown;

    public WorldTooltip()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        AddThemeStyleboxOverride("panel", AcuiArt.TooltipCard());
        _lines.AddThemeConstantOverride("separation", 1);
        _lines.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_lines);
    }

    /// <summary>Shows <paramref name="lines"/> beside the cursor at <paramref name="mouse"/>, or hides the card when null.</summary>
    public void Show(IReadOnlyList<HoverLine>? lines, Color nameColour, Vector2 mouse)
    {
        if (lines is null || lines.Count == 0) { Visible = false; _shown = null; return; }
        if (_shown is null || !_shown.SequenceEqual(lines))
        {
            _shown = lines;
            foreach (var child in _lines.GetChildren()) child.QueueFree();
            foreach (var line in lines) _lines.AddChild(Label(line, nameColour));
            ResetSize();
        }
        Visible = true;
        Place(mouse);
    }

    /// <summary>Below and right of the cursor, flipped to stay on screen.</summary>
    private void Place(Vector2 mouse)
    {
        var screen = GetViewportRect().Size;
        var size = GetCombinedMinimumSize();
        var at = mouse + new Vector2(CursorOffset, CursorOffset);
        if (at.X + size.X > screen.X - 4) at.X = mouse.X - CursorOffset - size.X;
        if (at.Y + size.Y > screen.Y - 4) at.Y = mouse.Y - CursorOffset - size.Y;
        Position = new Vector2(Mathf.Max(4, at.X), Mathf.Max(4, at.Y));
    }

    private static Label Label(HoverLine line, Color nameColour)
    {
        var label = new Label { Text = line.Text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", line.Tone == HoverTone.Name ? 15 : line.Tone == HoverTone.Hint ? 11 : 12);
        label.AddThemeColorOverride("font_color", line.Tone switch
        {
            HoverTone.Name => nameColour,
            HoverTone.Good => new Color(0.45f, 0.90f, 0.42f),
            HoverTone.Bad => new Color(1f, 0.36f, 0.30f),
            HoverTone.Dim => Palette.TextDim,
            HoverTone.Hint => new Color(0.55f, 0.55f, 0.55f),
            _ => Palette.Text,
        });
        return label;
    }
}
