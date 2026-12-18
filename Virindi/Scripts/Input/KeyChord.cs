using Godot;

// Namespace Virindi (not Virindi.Input), so it never shadows Godot.Input in code under Virindi.*.
namespace Virindi;

/// <summary>
/// One binding: a physical key (layout independent, so W stays where W is on AZERTY too) or a
/// mouse button, with optional Ctrl/Shift/Alt. Stored in keybinds.cfg as text, e.g. "W",
/// "Ctrl+1", "Mouse:Middle". A modifier key on its own ("Shift") is a valid binding too.
/// </summary>
public readonly record struct KeyChord(Key Key, MouseButton Mouse = MouseButton.None, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    public static readonly KeyChord None = default;

    public bool IsNone => Key == Key.None && Mouse == MouseButton.None;

    public static KeyChord Of(Key key) => new(key);

    public static bool IsModifierKey(Key key) =>
        key is Key.Shift or Key.Ctrl or Key.Alt or Key.Meta;

    /// <summary>The binding text written to keybinds.cfg.</summary>
    public override string ToString()
    {
        if (IsNone) return "";
        string prefix = (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "");
        return prefix + (Mouse != MouseButton.None ? "Mouse:" + Mouse : OS.GetKeycodeString(Key));
    }

    /// <summary>Parses <see cref="ToString"/>'s format; <see cref="None"/> for empty or unknown text.</summary>
    public static KeyChord Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return None;
        bool ctrl = false, shift = false, alt = false;
        string rest = text.Trim();
        while (true)
        {
            if (Strip(ref rest, "Ctrl+")) ctrl = true;
            else if (Strip(ref rest, "Shift+")) shift = true;
            else if (Strip(ref rest, "Alt+")) alt = true;
            else break;
        }
        if (rest.StartsWith("Mouse:", StringComparison.OrdinalIgnoreCase))
            return Enum.TryParse<MouseButton>(rest[6..], true, out var button) && button != MouseButton.None
                ? new KeyChord(Key.None, button, ctrl, shift, alt)
                : None;
        var key = OS.FindKeycodeFromString(rest);
        return key == Key.None ? None : new KeyChord(key, MouseButton.None, ctrl, shift, alt);
    }

    private static bool Strip(ref string text, string prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || text.Length == prefix.Length) return false;
        text = text[prefix.Length..];
        return true;
    }

    /// <summary>What to show the player: the key's label on their keyboard layout.</summary>
    public string Display()
    {
        if (IsNone) return "";
        string prefix = (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "");
        if (Mouse != MouseButton.None)
            return prefix + Mouse switch
            {
                MouseButton.Middle => "Middle Mouse",
                MouseButton.Xbutton1 => "Mouse 4",
                MouseButton.Xbutton2 => "Mouse 5",
                MouseButton.WheelUp => "Wheel Up",
                MouseButton.WheelDown => "Wheel Down",
                _ => Mouse.ToString(),
            };
        var shown = Key;
        if (Key is >= Key.A and <= Key.Z || Key is Key.Quoteleft or Key.Minus or Key.Equal or Key.Bracketleft or Key.Bracketright or Key.Semicolon or Key.Apostrophe or Key.Comma or Key.Period or Key.Slash or Key.Backslash)
        {
            try
            {
                var local = DisplayServer.KeyboardGetKeycodeFromPhysical(Key);
                if (local != Key.None) shown = local;
            }
            catch (Exception) { /* headless display server */ }
        }
        string name = shown switch
        {
            Key.Quoteleft => "`",
            Key.Minus => "-",
            Key.Equal => "=",
            Key.Bracketleft => "[",
            Key.Bracketright => "]",
            Key.Backslash => "\\",
            Key.Semicolon => ";",
            Key.Apostrophe => "'",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Slash => "/",
            Key.Up => "Up Arrow",
            Key.Down => "Down Arrow",
            Key.Left => "Left Arrow",
            Key.Right => "Right Arrow",
            Key.KpEnter => "Keypad Enter",
            _ => OS.GetKeycodeString(shown),
        };
        return prefix + name;
    }

    /// <summary>The InputMap event for this binding.</summary>
    public InputEvent? ToEvent()
    {
        if (Mouse != MouseButton.None)
            return new InputEventMouseButton { ButtonIndex = Mouse, CtrlPressed = Ctrl, ShiftPressed = Shift, AltPressed = Alt };
        if (Key == Key.None) return null;
        return new InputEventKey { PhysicalKeycode = Key, CtrlPressed = Ctrl, ShiftPressed = Shift, AltPressed = Alt };
    }

    /// <summary>
    /// The binding a key or mouse event describes, for rebinding. A modifier key on its own
    /// reports no modifiers (pressing Shift sets Shift's own flag).
    /// </summary>
    public static KeyChord FromEvent(InputEvent e)
    {
        switch (e)
        {
            case InputEventKey key:
            {
                var code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
                if (code == Key.None) return None;
                return IsModifierKey(code)
                    ? new KeyChord(code)
                    : new KeyChord(code, MouseButton.None, key.CtrlPressed, key.ShiftPressed, key.AltPressed);
            }
            case InputEventMouseButton mouse:
                return new KeyChord(Key.None, mouse.ButtonIndex, mouse.CtrlPressed, mouse.ShiftPressed, mouse.AltPressed);
            default:
                return None;
        }
    }
}
