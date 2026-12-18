using Godot;

namespace Virindi.Ui;

/// <summary>One line of an <see cref="AcppStatList"/>: a group heading, or a row.</summary>
public sealed class AcppStatItem
{
    public bool Heading { get; init; }
    public string Name { get; set; } = "";
    public Texture2D? Icon { get; set; }
    /// <summary>The base value in brackets, "(285)" ("" for none).</summary>
    public string Base { get; set; } = "";
    public string Value { get; set; } = "";
    public Color ValueColour { get; set; } = Acpp.Green;
    public Color NameColour { get; set; } = Acpp.Ink;
    public string Tooltip { get; set; } = "";
    /// <summary>What the row stands for (an attribute, a skill id).</summary>
    public object? Key { get; init; }
}

/// <summary>
/// The character pages' lists, drawn as the layouts place them. <see cref="Style.Stats"/>
/// (Attributes, Skills): headings 20 high with 10 above and 4 below, rows 28 high, every other
/// line shaded black at 60%, the icon 8 in, the name, the base value in brackets ending 56 from
/// the right, the value bold green in the last 48; the selected row ringed by a 1 line in
/// <c>#CAB06D</c>. <see cref="Style.Info"/> (Information): rows inset 10, 2 apart, 14 after a group,
/// the odd rows of a group shaded. Click a row to select it.
/// </summary>
public partial class AcppStatList : Control
{
    public enum Style { Stats, Info }

    private readonly Style _style;
    private readonly List<AcppStatItem> _items = new();
    private readonly List<float> _tops = new();
    private int _selected = -1;

    public AcppStatList(Style style = Style.Stats, int iconSize = 22)
    {
        _style = style;
        IconSize = iconSize;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public int IconSize { get; }

    public IReadOnlyList<AcppStatItem> Items => _items;

    /// <summary>A row was selected (clicked).</summary>
    public event Action<AcppStatItem>? Selected;

    public AcppStatItem? SelectedItem => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;

    public void SetItems(IEnumerable<AcppStatItem> items)
    {
        object? key = SelectedItem?.Key;
        _items.Clear();
        _items.AddRange(items);
        _selected = key is null ? -1 : _items.FindIndex(i => !i.Heading && Equals(i.Key, key));
        Layout();
    }

    /// <summary>Selects the row for <paramref name="key"/>, or the first row.</summary>
    public void Select(object? key)
    {
        int at = key is null ? -1 : _items.FindIndex(i => !i.Heading && Equals(i.Key, key));
        if (at < 0) at = _items.FindIndex(i => !i.Heading);
        _selected = at;
        QueueRedraw();
        if (SelectedItem is { } item) Selected?.Invoke(item);
    }

    /// <summary>The top of the line for <paramref name="key"/> (a heading's name or a row's key), or -1.</summary>
    public float TopOf(Func<AcppStatItem, bool> match)
    {
        int at = _items.FindIndex(i => match(i));
        return at < 0 ? -1 : _tops[at];
    }

    private const float Row = 28;

    private void Layout()
    {
        _tops.Clear();
        float y = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (_style == Style.Stats)
            {
                _tops.Add(y);
                y += item.Heading ? 34 : Row;
            }
            else
            {
                if (item.Heading)
                {
                    y += i == 0 ? 10 : 12; // 14 after a group: the row's gap of 2 is already there
                    _tops.Add(y);
                    y += 26;
                }
                else
                {
                    _tops.Add(y);
                    y += Row + 2;
                }
            }
        }
        CustomMinimumSize = new Vector2(0, y);
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        int groupRow = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            float y = _tops[i];
            if (item.Heading)
            {
                groupRow = 0;
                float markerY = _style == Style.Stats ? y + 10 : y;
                Acpp.DrawHeading(this, new Vector2(10, markerY), item.Name, w - 10);
                continue;
            }
            float inset = _style == Style.Info ? 10 : 0;
            var row = new Rect2(inset, y, w - 2 * inset, Row);
            bool shade = _style == Style.Stats ? i % 2 == 0 : groupRow % 2 == 1;
            groupRow++;
            if (shade) DrawRect(row, Acpp.RowShade);
            if (_style == Style.Stats)
            {
                if (item.Icon is { } icon) DrawTextureRect(icon, new Rect2(8, y + (Row - IconSize) / 2, IconSize, IconSize), false);
                else DrawRect(new Rect2(8, y + (Row - IconSize) / 2, IconSize, IconSize), new Color(0, 0, 0, 0.35f));
                float nameX = 8 + IconSize + 8;
                Acpp.DrawText(this, item.Name, new Rect2(nameX, y + 5, w - 56 - 50 - nameX, 17), 15, item.NameColour);
                Acpp.DrawText(this, item.Base, new Rect2(w - 56 - 60, y + 5, 60, 17), 15, Acpp.Ink, align: HorizontalAlignment.Right);
                // A value with no base beside it (a vital's "600/689") may take the base's room.
                float valueWidth = item.Base == "" ? 120 : 40;
                Acpp.DrawText(this, item.Value, new Rect2(w - 8 - valueWidth, y + 5, valueWidth, 17), 15, item.ValueColour, true, HorizontalAlignment.Right);
            }
            else
            {
                Acpp.DrawText(this, item.Name, new Rect2(inset + 8, y + 5, w * 0.6f, 17), 15, item.NameColour);
                Acpp.DrawText(this, item.Value, new Rect2(inset + 8, y + 5, row.Size.X - 16, 17), 15, item.ValueColour, true, HorizontalAlignment.Right);
            }
            if (i == _selected)
            {
                var c = Acpp.SelectLine;
                DrawRect(new Rect2(row.Position.X, y, row.Size.X, 1), c);
                DrawRect(new Rect2(row.Position.X, y + Row - 1, row.Size.X, 1), c);
                DrawRect(new Rect2(row.Position.X, y + 1, 1, Row - 2), c);
                DrawRect(new Rect2(row.End.X - 1, y + 1, 1, Row - 2), c);
            }
        }
    }

    private int At(Vector2 p)
    {
        for (int i = 0; i < _items.Count; i++)
            if (!_items[i].Heading && p.Y >= _tops[i] && p.Y < _tops[i] + Row) return i;
        return -1;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b && At(b.Position) is >= 0 and var i)
        {
            _selected = i;
            QueueRedraw();
            Selected?.Invoke(_items[i]);
            AcceptEvent();
        }
    }

    public override string _GetTooltip(Vector2 atPosition) => At(atPosition) is >= 0 and var i ? _items[i].Tooltip : "";
}

/// <summary>
/// A list of 32 high rows on ACUI's row pieces (row_ready, row_hover, row_selected), as the
/// Spellbook's and Titles' lists: an optional icon 28 at 8 in, the text 15 with a black shadow
/// (gold on the hovered and selected rows, else ink), cut with an ellipsis. Click selects,
/// double-click activates; rows can be dragged and can show a card of their own on hover.
/// </summary>
public partial class AcppRowList : Control
{
    public sealed record Entry(string Text, Texture2D? Icon, object Key, Color? Colour = null);

    private readonly List<Entry> _entries = new();
    private readonly bool _icons;
    private int _hover = -1, _selected = -1, _tipRow = -1;

    public AcppRowList(bool icons)
    {
        _icons = icons;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        TextureFilter = TextureFilterEnum.Linear;
    }

    public const float RowHeight = 32;

    public IReadOnlyList<Entry> Entries => _entries;

    public event Action<Entry>? Selected;
    public event Action<Entry>? Activated;

    /// <summary>The data a dragged row carries (null: rows do not drag).</summary>
    public Func<Entry, (Variant Data, Texture2D? Preview)?>? DragData { get; set; }

    /// <summary>A row's card for its hover (null: none).</summary>
    public Func<Entry, Control?>? Card { get; set; }

    public Entry? SelectedEntry => _selected >= 0 && _selected < _entries.Count ? _entries[_selected] : null;

    public void SetEntries(IEnumerable<Entry> entries)
    {
        object? key = SelectedEntry?.Key;
        _entries.Clear();
        _entries.AddRange(entries);
        _selected = key is null ? -1 : _entries.FindIndex(e => Equals(e.Key, key));
        _hover = -1;
        CustomMinimumSize = new Vector2(0, _entries.Count * RowHeight);
        QueueRedraw();
    }

    public void Select(object? key, bool notify = true)
    {
        _selected = key is null ? -1 : _entries.FindIndex(e => Equals(e.Key, key));
        QueueRedraw();
        if (notify && SelectedEntry is { } entry) Selected?.Invoke(entry);
    }

    public override void _Draw()
    {
        float w = Size.X;
        for (int i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            float y = i * RowHeight;
            string state = i == _selected ? "row_selected" : i == _hover ? "row_hover" : "row_ready";
            Acpp.DrawNine(this, state, new Rect2(0, y, w, RowHeight));
            float x = 8;
            if (_icons)
            {
                if (e.Icon is { } icon) DrawTextureRect(icon, new Rect2(8, y + 2, 28, 28), false);
                else DrawRect(new Rect2(8, y + 2, 28, 28), new Color(0.2f, 0.3f, 0.5f));
                x = 44;
            }
            var colour = i == _selected || i == _hover ? Acpp.Gold : e.Colour ?? Acpp.Ink;
            Acpp.DrawText(this, e.Text, new Rect2(x, y + 7, w - x - 8, 18), 15, colour, shadow: 1);
        }
    }

    private int At(Vector2 p) => p.Y < 0 ? -1 : (int)(p.Y / RowHeight) is var i && i < _entries.Count ? i : -1;

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m)
        {
            int at = At(m.Position);
            if (at != _hover) { _hover = at; QueueRedraw(); }
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b && At(b.Position) is >= 0 and var i)
        {
            _selected = i;
            QueueRedraw();
            Selected?.Invoke(_entries[i]);
            if (b.DoubleClick) Activated?.Invoke(_entries[i]);
            AcceptEvent();
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hover >= 0) { _hover = -1; QueueRedraw(); }
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        _tipRow = At(atPosition);
        return _tipRow >= 0 && Card is not null ? $"{_entries[_tipRow].Text}#{_tipRow}" : "";
    }

    public override GodotObject? _MakeCustomTooltip(string forText) =>
        _tipRow >= 0 && _tipRow < _entries.Count ? Card?.Invoke(_entries[_tipRow]) : null;

    public override Variant _GetDragData(Vector2 atPosition)
    {
        if (DragData is null || At(atPosition) is not (>= 0 and var i) || DragData(_entries[i]) is not { } drag) return default;
        if (drag.Preview is { } picture)
            SetDragPreview(new TextureRect { Texture = picture, Size = new Vector2(32, 32), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered });
        return drag.Data;
    }
}
