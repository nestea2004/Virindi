using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The small card that follows the mouse over things in the world, in AC++'s titled tooltip form
/// (layouts/windows/tooltip, standards tooltip.md): the tooltip piece, 9 at the sides and 3 above
/// and below inside its frame; the name bold 13 on a 19 line (gold; Virindi keeps the reaction or
/// quality colour it is given when that is not plain text), then lines in 13 on 19 lines (level,
/// kind, allegiance, health, value), a hairline, and the muted hint for what clicking does.
/// Wraps by words within 320. Never takes the mouse. Main thread only.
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
        AddThemeStyleboxOverride("panel", HoverCard.TooltipBox());
        _lines.AddThemeConstantOverride("separation", 0);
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
            for (int i = 0; i < lines.Count; i++)
            {
                // The hint is its own group, under a hairline.
                if (i > 0 && lines[i].Tone == HoverTone.Hint && lines[i - 1].Tone != HoverTone.Hint) _lines.AddChild(HoverCard.TooltipHairline());
                _lines.AddChild(Label(lines[i], nameColour));
            }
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

    private const float MaxText = 320 - 2 * 11;

    private static Label Label(HoverLine line, Color nameColour)
    {
        bool title = line.Tone == HoverTone.Name;
        var colour = line.Tone switch
        {
            HoverTone.Name => nameColour == default || nameColour.IsEqualApprox(Palette.Text) || nameColour.IsEqualApprox(Colors.White) ? HoverCard.Gold : nameColour,
            HoverTone.Good => HoverCard.Green,
            HoverTone.Bad => HoverCard.Red,
            HoverTone.Dim or HoverTone.Hint => HoverCard.Muted,
            _ => HoverCard.Ink,
        };
        var label = HoverCard.TooltipText(line.Text, colour, title);
        if (Palette.Serif.GetStringSize(line.Text, HorizontalAlignment.Left, -1, 13).X > MaxText)
            label = HoverCard.TooltipText(line.Text, colour, title, wrap: MaxText);
        return label;
    }
}
