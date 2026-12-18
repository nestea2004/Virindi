using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// Every action from <see cref="Keybinds"/> with its two bindings. Click a binding and press a
/// key (with Ctrl/Shift/Alt if wanted), or a middle/side mouse button; Escape cancels and
/// right-click clears. A key already used elsewhere moves here and the status line says from where.
/// </summary>
public partial class KeybindingsTab : VBoxContainer
{
    private readonly Dictionary<(string Action, int Slot), Button> _buttons = new();
    private readonly Label _status = new();
    private readonly ScrollContainer _scroll;
    private (string Action, int Slot)? _capturing;
    private Key _pendingModifier;

    public bool IsCapturing => _capturing is not null;

    public KeybindingsTab()
    {
        AddThemeConstantOverride("separation", 8);

        var top = new HBoxContainer();
        top.AddChild(new Label
        {
            Text = "Click a binding and press a key. Right-click clears it, Esc cancels.",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        });
        var reset = new Button { Text = "Reset all keys", CustomMinimumSize = new Vector2(140, 30) };
        reset.Pressed += () =>
        {
            CancelCapture();
            Keybinds.ResetToDefaults();
            _status.Text = "All keys restored to their defaults.";
        };
        top.AddChild(reset);
        AddChild(top);

        _scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(list);
        AddChild(_scroll);

        string? category = null;
        foreach (var info in Keybinds.Actions)
        {
            if (info.Category != category)
            {
                category = info.Category;
                if (list.GetChildCount() > 0) list.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
                list.AddChild(OptionsTheme.Heading(category));
            }
            list.AddChild(Row(info));
        }

        _status.AddThemeColorOverride("font_color", Palette.TextDim);
        _status.AddThemeFontSizeOverride("font_size", 13);
        _status.CustomMinimumSize = new Vector2(0, 20);
        AddChild(_status);
        Refresh();
    }

    public override void _EnterTree() => Keybinds.Changed += Refresh;
    public override void _ExitTree() => Keybinds.Changed -= Refresh;

    private HBoxContainer Row(ActionInfo info)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(new Label { Text = info.Label, SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center });
        for (int slot = 0; slot < Keybinds.Slots; slot++)
        {
            int s = slot;
            var button = new Button
            {
                CustomMinimumSize = new Vector2(180, 28),
                Disabled = info.Fixed,
                TooltipText = info.Fixed ? "This key is fixed" : "",
                ClipText = true,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            // ACUI's key cells: the low red button (2 px frame).
            button.AddThemeStyleboxOverride("normal", AcuiArt.Nine("button_red_low", 10, 3, 10, 3));
            button.AddThemeStyleboxOverride("hover", AcuiArt.Nine("button_red_low_hover", 10, 3, 10, 3));
            button.AddThemeStyleboxOverride("pressed", AcuiArt.Nine("button_red_low_pressed", 10, 4, 10, 2));
            button.AddThemeStyleboxOverride("hover_pressed", AcuiArt.Nine("button_red_low_pressed", 10, 4, 10, 2));
            button.AddThemeStyleboxOverride("disabled", AcuiArt.Nine("button_grey_disabled", 10, 3, 10, 3));
            button.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } && !info.Fixed && _capturing is null)
                {
                    Keybinds.Clear(info.Id, s);
                    _status.Text = $"{info.Label}: {(s == 0 ? "primary" : "secondary")} key cleared.";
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
            button.Text = capturing ? "Press a key..." : chord.IsNone ? "-" : chord.Display();
            var colour = capturing ? Palette.Text
                : chord.IsNone ? Palette.TextDim
                : counts.GetValueOrDefault(chord) > 1 ? OptionsTheme.Conflict
                : Palette.Gold;
            button.AddThemeColorOverride("font_color", colour);
            button.AddThemeColorOverride("font_hover_color", colour);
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
        _status.Text = "";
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
