using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// While an item is picked up to use on something (a salvage bag on the tinkering window, a kit,
/// a mana stone, a key: <see cref="InventoryContext.Armed"/>), a glowing ring at the mouse with the
/// item's icon beside it, so it's plain that the next click uses it. Gone once it's used or put
/// down (Esc, right-click, or a click on the item again). It never takes the mouse.
/// </summary>
public partial class ArmedCursor : Control
{
    private static readonly Color Ring = new(0.36f, 0.92f, 0.86f);
    private const float Radius = 16, IconSize = 32;

    private readonly InventoryContext _context;
    private Texture2D? _icon;
    private float _time;

    /// <summary>Dev previews: a fixed point to show it at instead of the mouse (they never move the real pointer).</summary>
    public Vector2? At { get; set; }

    public ArmedCursor(InventoryContext context)
    {
        _context = context;
        MouseFilter = MouseFilterEnum.Ignore;
        TopLevel = true;
        Size = new Vector2(IconSize + 40, IconSize + 40);
        Visible = false;
        context.ArmedChanged += Show;
    }

    public override void _ExitTree() => _context.ArmedChanged -= Show;

    private void Show(AcClient.Core.World.WorldObject? item)
    {
        _icon = item is null ? null : _context.Icons?.For(item);
        Visible = item is not null;
        _time = 0;
        Follow();
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _time += (float)delta;
        Follow();
        QueueRedraw();
    }

    private void Follow() => Position = (At ?? GetViewport().GetMousePosition()) - new Vector2(Radius + 4, Radius + 4);

    public override void _Draw()
    {
        var at = new Vector2(Radius + 4, Radius + 4); // the mouse point
        float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 6f);
        DrawArc(at, Radius + 3 * pulse, 0, Mathf.Tau, 40, new Color(Ring, 0.35f * (1 - pulse)), 4, true);
        DrawArc(at, Radius, 0, Mathf.Tau, 40, new Color(Ring, 0.95f), 2, true);
        var box = new Rect2(at + new Vector2(Radius - 2, Radius - 2), new Vector2(IconSize, IconSize));
        DrawRect(box.Grow(2), new Color(0, 0, 0, 0.75f));
        DrawRect(box.Grow(2), new Color(Ring, 0.9f), false, 1.5f);
        if (_icon is not null) Hud.HudArt.DrawIcon(this, _icon, box);
    }
}
