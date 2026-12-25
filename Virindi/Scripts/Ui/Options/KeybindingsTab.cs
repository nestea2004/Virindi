using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// The Keybinds page, as AC++ lays it out (ACUI layouts/windows/settings/keybinds): the group list
/// at the left (190 wide, rows of 32), the key table from 24 right of it (head 29, rows 30;
/// Command, Key 1, Key 2), each key a low red cell 24 high 4 in from its column, a status line 12
/// under the table where AC++ names the key file, and Defaults at the bottom right. Click a key and
/// press a key (with Ctrl/Shift/Alt if wanted), or a middle/side mouse button; Escape cancels and
/// right-click clears. A key already used elsewhere moves here and the status line says from where.
/// </summary>
public partial class KeybindingsTab : Control
{
    private const float ListWidth = 190, ListRow = 32, TableX = ListWidth + 24, TableHeight = 494, HeadRow = 29, KeyRow = 30, KeyColumn = 117.06f;

    private readonly Dictionary<(string Action, int Slot), Button> _buttons = new();
    private readonly Label _status;
    private readonly ScrollContainer _scroll;
    private readonly VBoxContainer _rows;
    private readonly List<(string Category, Button Row)> _groups = new();
    private (string Action, int Slot)? _capturing;
    private Key _pendingModifier;
    private string _group = "";

    /// <summary>Defaults was pressed (the window asks, then resets the keys).</summary>
    public event Action? DefaultsPressed;

    public bool IsCapturing => _capturing is not null;

    public KeybindingsTab()
    {
        MouseFilter = MouseFilterEnum.Pass;
        var categories = Keybinds.Actions.Select(a => a.Category).Distinct().ToList();

        var list = MenuKit.ListBox();
        list.Position = Vector2.Zero;
        list.Size = new Vector2(ListWidth, categories.Count * ListRow);
        AddChild(list);
        var groupStack = new VBoxContainer();
        groupStack.AddThemeConstantOverride("separation", 0);
        list.AddChild(groupStack);
        foreach (var category in categories)
        {
            var row = new Button { Text = category, ToggleMode = true, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, ListRow) };
            row.AddThemeStyleboxOverride("normal", AcuiArt.Row("ready", 8, 4));
            row.AddThemeStyleboxOverride("hover", AcuiArt.Row("hover", 8, 4));
            row.AddThemeStyleboxOverride("pressed", AcuiArt.Row("selected", 8, 4));
            row.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Row("selected", 8, 4));
            row.AddThemeColorOverride("font_pressed_color", MenuKit.Gold);
            row.AddThemeColorOverride("font_hover_pressed_color", MenuKit.Gold);
            MenuKit.Shadow(row);
            row.Pressed += () => ShowGroup(category);
            groupStack.AddChild(row);
            _groups.Add((category, row));
        }

        var table = MenuKit.ListBox();
        table.Position = new Vector2(TableX, 0);
        table.Size = new Vector2(840 - TableX, TableHeight);
        AddChild(table);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 0);
        table.AddChild(stack);
        stack.AddChild(new Head { CustomMinimumSize = new Vector2(0, HeadRow) });
        _scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        stack.AddChild(_scroll);
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 0);
        _scroll.AddChild(_rows);

        _status = MenuKit.Text("Click a key and press a key. Right-click clears it, Escape cancels.", MenuKit.Muted);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.Position = new Vector2(TableX, TableHeight + 12);
        _status.Size = new Vector2(840 - TableX, 32);
        AddChild(_status);

        var defaults = MenuKit.Button("Defaults", () => { CancelCapture(); DefaultsPressed?.Invoke(); });
        defaults.TooltipText = "Restore every key to its default";
        defaults.Position = new Vector2(840 - 96, 582 - 32);
        AddChild(defaults);

        ShowGroup(categories.FirstOrDefault() ?? "");
    }

    public override void _EnterTree() => Keybinds.Changed += Refresh;
    public override void _ExitTree() => Keybinds.Changed -= Refresh;

    /// <summary>Shows one group's commands in the table.</summary>
    private void ShowGroup(string category)
    {
        CancelCapture();
        _group = category;
        foreach (var (name, row) in _groups) row.SetPressedNoSignal(name == category);
        _buttons.Clear();
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        foreach (var info in Keybinds.Actions.Where(a => a.Category == category)) _rows.AddChild(Row(info));
        _scroll.ScrollVertical = 0;
        Refresh();
    }

    /// <summary>The table's head: Command, Key 1, Key 2 in the head's gold, a thin line under it.</summary>
    private sealed partial class Head : Control
    {
        public override void _Draw()
        {
            var font = Palette.SerifBold;
            float baseline = (28 - font.GetHeight(MenuKit.BodySize)) / 2 + font.GetAscent(MenuKit.BodySize);
            float keys = Size.X - 14 - Keybinds.Slots * KeyColumn;
            DrawString(font, new Vector2(8, baseline), "Command", HorizontalAlignment.Left, -1, MenuKit.BodySize, MenuKit.TableHead);
            for (int slot = 0; slot < Keybinds.Slots; slot++)
                DrawString(font, new Vector2(keys + slot * KeyColumn + 8, baseline), $"Key {slot + 1}", HorizontalAlignment.Left, -1, MenuKit.BodySize, MenuKit.TableHead);
            DrawRect(new Rect2(0, 28, Size.X - 14, 1), MenuKit.Line);
        }
    }

    private Control Row(ActionInfo info)
    {
        var row = new Control { CustomMinimumSize = new Vector2(0, KeyRow), SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        var label = MenuKit.Text(info.Label);
        label.Position = new Vector2(8, 0);
        label.Size = new Vector2(300, KeyRow);
        row.AddChild(label);
        for (int slot = 0; slot < Keybinds.Slots; slot++)
        {
            int s = slot;
            var button = new Button
            {
                Disabled = info.Fixed,
                TooltipText = info.Fixed ? "This key is fixed" : "",
                ClipText = true,
                FocusMode = FocusModeEnum.None,
            };
            // The key cell: the low red button, 24 high, 4 in from its column's sides.
            button.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_red_low", 6, 2, 6, 2));
            button.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_red_low_hover", 6, 2, 6, 2));
            button.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_red_low_pressed", 6, 3, 6, 1));
            button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_red_low_pressed", 6, 3, 6, 1));
            button.AddThemeStyleboxOverride("disabled", AcuiArt.Nine("button_red_low_disabled", 6, 2, 6, 2));
            button.AddThemeFontSizeOverride("font_size", 13);
            button.AnchorLeft = button.AnchorRight = 1;
            button.OffsetLeft = -14 - (Keybinds.Slots - s) * KeyColumn + 4; // the scrollbar's 14 kept clear
            button.OffsetRight = button.OffsetLeft + KeyColumn - 8;
            button.OffsetTop = 3;
            button.OffsetBottom = 27;
            button.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } && !info.Fixed && _capturing is null)
                {
                    Keybinds.Clear(info.Id, s);
                    _status.Text = $"{info.Label}: {(s == 0 ? "Key 1" : "Key 2")} cleared.";
                    button.AcceptEvent();
                }
            };
            button.Pressed += () => StartCapture(info.Id, s);
            _buttons[(info.Id, s)] = button;
            row.AddChild(button);
        }
        return row;
    }

    private void Refresh()
    {
        // A chord used more than once (possible after hand-editing keybinds.cfg) shows red.
        var counts = new Dictionary<KeyChord, int>();
        foreach (var info in Keybinds.Actions)
        for (int slot = 0; slot < Keybinds.Slots; slot++)
        {
            var chord = Keybinds.Get(info.Id, slot);
            if (!chord.IsNone) counts[chord] = counts.GetValueOrDefault(chord) + 1;
        }
        foreach (var ((action, slot), button) in _buttons)
        {
            var chord = Keybinds.Get(action, slot);
            bool capturing = _capturing == (action, slot);
            button.Text = capturing ? "Press a Key" : chord.IsNone ? "" : chord.Display();
            // Capturing shows the cell's held look; a chord used twice shows red.
            button.SetPressedNoSignal(capturing);
            button.ToggleMode = capturing;
            var colour = counts.GetValueOrDefault(chord) > 1 && !capturing ? OptionsTheme.Conflict : MenuKit.Ink;
            foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
                button.AddThemeColorOverride(c, colour);
        }
    }

    private void StartCapture(string action, int slot)
    {
        _capturing = (action, slot);
        _pendingModifier = Key.None;
        _status.Text = $"Press a key for {Keybinds.Info(action)?.Label}...";
        Refresh();
        if (_buttons.TryGetValue((action, slot), out var button)) _scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, button);
    }

    public void CancelCapture()
    {
        if (_capturing is null) return;
        _capturing = null;
        _status.Text = "Click a key and press a key. Right-click clears it, Escape cancels.";
        Refresh();
    }

    private void Finish(KeyChord chord)
    {
        if (_capturing is not { } target) return;
        _capturing = null;
        var info = Keybinds.Info(target.Action)!;
        if (Keybinds.Get(GameAction.Menu) == chord)
        {
            _status.Text = $"{chord.Display()} is reserved for the game menu.";
            Refresh();
            return;
        }
        var displaced = Keybinds.Rebind(target.Action, target.Slot, chord);
        _status.Text = displaced.Count == 0
            ? $"{info.Label}: {chord.Display()}"
            : $"{info.Label}: {chord.Display()} (removed from {string.Join(", ", displaced.Select(d => d.Action.Label))})";
        Refresh();
    }

    /// <summary>While capturing, take every key and mouse button before the game or chat sees it.</summary>
    public override void _Input(InputEvent e)
    {
        if (_capturing is null || !IsVisibleInTree()) return;
        switch (e)
        {
            case InputEventKey key:
            {
                var code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
                if (key.Echo) break;
                if (key.Pressed)
                {
                    if (code == Key.Escape) CancelCapture();
                    else if (KeyChord.IsModifierKey(code)) _pendingModifier = code;
                    else Finish(KeyChord.FromEvent(key));
                }
                else if (KeyChord.IsModifierKey(code) && code == _pendingModifier)
                {
                    Finish(KeyChord.Of(code)); // a modifier pressed and released on its own
                }
                break;
            }
            case InputEventMouseButton { Pressed: true } mouse:
                if (mouse.ButtonIndex is MouseButton.Middle or MouseButton.Xbutton1 or MouseButton.Xbutton2)
                    Finish(KeyChord.FromEvent(mouse));
                else if (mouse.ButtonIndex is MouseButton.Left or MouseButton.Right)
                    CancelCapture();
                else
                    return; // let the wheel scroll the list
                break;
            case InputEventMouseButton:
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }
}
