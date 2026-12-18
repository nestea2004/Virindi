using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// The WoW-style arrow tab at the right end of a buff bar section: the arrow points right (fold
/// the icons in) while the section is expanded and left (spread them out) while it is collapsed.
/// It only draws; <see cref="BuffBar"/> handles its clicks and wheel through <see cref="Mouse"/>.
/// </summary>
public partial class BuffTab : Control
{
    private bool _collapsed;
    private bool _hover;

    public BuffTab()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; QueueRedraw(); };
    }

    public bool Collapsed
    {
        get => _collapsed;
        set { _collapsed = value; QueueRedraw(); }
    }

    /// <summary>Gets every mouse event; return true to accept it.</summary>
    public Func<InputEvent, bool>? Mouse { get; set; }

    public override void _GuiInput(InputEvent e)
    {
        if (Mouse?.Invoke(e) == true) AcceptEvent();
    }

    public override void _Draw()
    {
        // A sliver of the ACUI thin-border panel holding a page arrow: right folds the icons in, left spreads them out.
        var rect = new Rect2(Vector2.Zero, Size);
        HudArt.DrawThinPanel(this, rect, _hover ? 0.95f : 0.6f, _hover ? HudArt.BevelGold : null);
        string piece = "page_arrow_" + (_collapsed ? "left" : "right") + (_hover ? "_hover" : "");
        var box = new Vector2(Math.Min(10, Size.X - 2), Math.Min(14, Size.Y - 4));
        HudArt.DrawWhole(this, piece, new Rect2(((Size - box) / 2).Round(), box), 3);
    }
}
