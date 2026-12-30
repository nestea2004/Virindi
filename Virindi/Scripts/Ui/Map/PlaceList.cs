using AcClient.Core.World.Map;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.Map;

/// <summary>
/// The map's list of places: two lines each, the name and where it is. Only the rows on screen are
/// drawn, so thousands cost no more than ten. Wheel or drag the bar to scroll; click to pick,
/// double-click or shift-click a dungeon to open its own map, or a portal to go to where it leads.
/// </summary>
public partial class PlaceList : Control
{
    private const int RowHeight = 40, Bar = 10;
    private IReadOnlyList<MapPlace> _items = [];
    private float _scroll;
    private int _hover = -1;
    private bool _dragging;

    public PlaceList()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public event Action<MapPlace>? Picked;
    /// <summary>A dungeon, or a portal whose end is known, was double-clicked or shift-clicked.</summary>
    public event Action<MapPlace>? Opened;
    public MapPlace? Selected { get; private set; }
    public string Nothing { get; set; } = "Nothing found.";

    public void Show(IReadOnlyList<MapPlace> items)
    {
        _items = items;
        _scroll = 0;
        _hover = -1;
        QueueRedraw();
    }

    public void Select(MapPlace? place) { Selected = place; QueueRedraw(); }

    private float Most => MathF.Max(0, _items.Count * RowHeight - Size.Y);

    private Rect2 Thumb
    {
        get
        {
            float h = MathF.Max(24, Size.Y * Size.Y / MathF.Max(1, _items.Count * RowHeight));
            return new Rect2(Size.X - Bar + 2, Most <= 0 ? 0 : _scroll / Most * (Size.Y - h), Bar - 4, h);
        }
    }

    private int RowAt(Vector2 p)
    {
        int i = (int)((p.Y + _scroll) / RowHeight);
        return p.X < Size.X - Bar && i >= 0 && i < _items.Count ? i : -1;
    }

    /// <summary>For previews: the middle of the row naming <paramref name="name"/>, if it is on screen.</summary>
    public Vector2? RowOf(string name)
    {
        for (int i = 0; i < _items.Count; i++)
            if (_items[i].Name == name && (i + 0.5f) * RowHeight - _scroll is >= 0 and var y && y < Size.Y) return new Vector2(Size.X / 2, y);
        return null;
    }

    private void ScrollTo(float y) { _scroll = Math.Clamp(y, 0, Most); QueueRedraw(); }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                ScrollTo(_scroll + (wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1) * RowHeight * 2);
                _hover = RowAt(wheel.Position);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } left:
                _dragging = left.Pressed && Most > 0 && left.Position.X >= Size.X - Bar;
                if (left.Pressed && RowAt(left.Position) is >= 0 and var row)
                {
                    var place = _items[row];
                    Select(place);
                    if ((left.DoubleClick || left.ShiftPressed) && (place.Kind == PlaceKind.Dungeon || place.Exit is not null)) Opened?.Invoke(place);
                    else Picked?.Invoke(place);
                }
                AcceptEvent();
                break;
            case InputEventMouseMotion motion:
                if (_dragging) ScrollTo(_scroll + motion.Relative.Y * Most / MathF.Max(1, Size.Y - Thumb.Size.Y));
                int hover = RowAt(motion.Position);
                if (hover != _hover) { _hover = hover; QueueRedraw(); }
                break;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hover >= 0) { _hover = -1; QueueRedraw(); }
        if (what == NotificationResized) ScrollTo(_scroll);
    }

    public override void _Draw()
    {
        if (_items.Count == 0)
        {
            DrawMultilineString(Palette.Serif, new Vector2(12, 26), Nothing, HorizontalAlignment.Left, Size.X - 24, 14, -1, MenuKit.Muted);
            return;
        }
        for (int i = Math.Max(0, (int)(_scroll / RowHeight)); i < _items.Count && i * RowHeight < _scroll + Size.Y; i++)
        {
            var p = _items[i];
            float y = i * RowHeight - _scroll;
            bool selected = p == Selected;
            if (selected || i == _hover) DrawRect(new Rect2(0, y, Size.X - Bar, RowHeight), selected ? new Color(0.24f, 0.19f, 0.12f) : MenuKit.RowSelected);
            DrawRect(new Rect2(8, y + RowHeight - 1, Size.X - Bar - 16, 1), new Color(MenuKit.Line, 0.25f));
            AtlasCanvas.DrawIcon(this, p.Kind, new Vector2(17, y + 19));
            float wide = Size.X - Bar - 40;
            DrawString(Palette.Serif, new Vector2(33, y + 17), Fit(p.Name, wide, 15), HorizontalAlignment.Left, wide, 15, selected ? MenuKit.Gold : MenuKit.Ink);
            string level = Level(p);
            DrawString(Palette.Serif, new Vector2(33, y + 33), p.Coordinates + (level == "" ? "" : $"   {level}"), HorizontalAlignment.Left, wide, 12, MenuKit.Muted);
        }
        if (Most > 0)
        {
            DrawRect(new Rect2(Size.X - Bar + 2, 0, Bar - 4, Size.Y), new Color(0, 0, 0, 0.5f));
            DrawRect(Thumb, MenuKit.Line);
        }
    }

    public static string Level(MapPlace p) =>
        p.MinLevel <= 0 ? p.Kind == PlaceKind.Dungeon ? "Any level" : "" : p.MaxLevel > 0 ? $"Level {p.MinLevel}-{p.MaxLevel}" : $"Level {p.MinLevel}+";

    private static string Fit(string text, float width, int size)
    {
        float W(string s) => Palette.Serif.GetStringSize(s, HorizontalAlignment.Left, -1, size).X;
        if (W(text) <= width) return text;
        while (text.Length > 1 && W(text + "...") > width) text = text[..^1];
        return text.TrimEnd() + "...";
    }
}
