using Godot;
using ImGuiNET;
using RynthCore.Engine;

namespace Virindi.Plugins;

/// <summary>
/// Draws RynthCore's bar and panels over the game and gives them the mouse and keyboard while they want
/// them. They are drawn in real pixels whatever the interface scale, so their text stays sharp.
/// Added to the window's root, so it sees input before the game's own windows.
/// </summary>
public partial class RynthUiLayer : CanvasLayer
{
    private static ImageTexture? _font; // the panels live as long as the program, and so does their font
    private static readonly List<Texture2D?> Pictures = new(); // by the number a batch gives, from 2 (1: the font)
    private static readonly Dictionary<Texture2D, int> Numbers = new();
    private static readonly HashSet<int> Made = new(); // the plugins' own, which they may free
    private readonly List<Rid> _items = new();
    private readonly List<int> _drawn = new(); // what each item holds: an unchanged batch isn't sent again
    private Node2D _canvas = null!;
    private int _used;
    private float _factor = 1f;
    private readonly HashSet<MouseButton> _held = new();
    private readonly HashSet<ImGuiKey> _keys = new();

    /// <summary>Where the panels keep their settings and places.</summary>
    public string Folder { get; init; } = ProjectSettings.GlobalizePath("user://rynth");
    /// <summary>The game menu is open, or a portal is: the panels stay back.</summary>
    public Func<bool>? Blocked { get; set; }
    /// <summary>The player asked for the bar and panels to be put away.</summary>
    public bool PutAway { get; set; }

    /// <summary>Seconds spent building and drawing the panels, added up (the preview reads it).</summary>
    public double Spent { get; set; }

    private bool Live => Visible && !PutAway && Blocked?.Invoke() != true;
    public bool Typing => Live && RynthUi.Typing;

    public override void _Ready()
    {
        Layer = 4;
        Name = "RynthUi";
        _factor = Factor();
        RynthUi.Failed = e => GD.PushWarning("[Plugins] a RynthCore panel failed: " + e.Message);
        RynthUi.Start(Folder, _factor);
        AddChild(_canvas = new Node2D { TextureFilter = CanvasItem.TextureFilterEnum.Linear });
    }

    public override void _ExitTree()
    {
        RynthUi.EndChat();
        RynthUi.MouseAway();
        foreach (var item in _items) RenderingServer.FreeRid(item);
        _items.Clear();
    }

    /// <summary>The number by which the panels can draw a picture (zero for none).</summary>
    public static IntPtr Picture(Texture2D? texture)
    {
        if (texture is null) return 0;
        if (!Numbers.TryGetValue(texture, out int n)) { Numbers[texture] = n = Pictures.Count + 2; Pictures.Add(texture); }
        return n;
    }

    /// <summary>A plugin's own pixels as a picture. Numbers aren't used twice: a batch is told apart by them. Main thread, where plugins draw.</summary>
    public static IntPtr MakePicture(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (OS.GetThreadCallerId() != OS.GetMainThreadId()) return 0;
        var number = Picture(ImageTexture.CreateFromImage(Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba.ToArray())));
        Made.Add((int)number);
        return number;
    }
    public static void FreePicture(IntPtr picture)
    {
        if (OS.GetThreadCallerId() != OS.GetMainThreadId() || !Made.Remove((int)picture)) return;
        int at = (int)picture - 2;
        if (Pictures[at] is { } texture) Numbers.Remove(texture);
        Pictures[at] = null;
    }

    private float Factor() => GetTree().Root.ContentScaleFactor;

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("plugin windows");
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        Build(delta);
        Spent += System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
    }

    private void Build(double delta)
    {
        float factor = Factor();
        if (factor != _factor) { _factor = factor; RynthUi.Rescale(factor); }
        Scale = Vector2.One / _factor;
        _canvas.Visible = Live;
        if (!Live) { RynthUi.EndChat(); RynthUi.MouseAway(); Show(0); return; }
        if (Input.MouseMode == Input.MouseModeEnum.Captured) RynthUi.MouseAway();
        var size = GetViewport().GetVisibleRect().Size * _factor;
        if (!RynthUi.Frame(new System.Numerics.Vector2(size.X, size.Y), (float)delta)) return;
        if (RynthUi.FontsChanged || _font is null)
        {
            var (pixels, w, h) = RynthUi.FontPicture();
            _font = ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rgba8, pixels));
            for (int i = 0; i < _drawn.Count; i++) _drawn[i] = 1; // everything again, with the new letters
        }
        _used = 0;
        unsafe { RynthUi.Draw(Batch); }
        Show(_used);
    }

    private void Show(int count)
    {
        for (int i = count; i < _items.Count; i++)
        {
            if (_drawn[i] == 0) continue;
            _drawn[i] = 0;
            RenderingServer.CanvasItemClear(_items[i]);
        }
    }

    private unsafe void Batch(System.Numerics.Vector4 clip, ImDrawVert* corners, int cornerCount, ushort* indices, int indexCount, IntPtr texture)
    {
        if (_used == _items.Count)
        {
            var made = RenderingServer.CanvasItemCreate();
            RenderingServer.CanvasItemSetParent(made, _canvas.GetCanvasItem());
            RenderingServer.CanvasItemSetDrawIndex(made, _items.Count);
            _items.Add(made);
            _drawn.Add(0);
        }
        // Only the corners this batch uses: a list's batches share one run of them.
        int low = int.MaxValue, high = 0;
        for (int i = 0; i < indexCount; i++) { int at = indices[i]; if (at < low) low = at; if (at > high) high = at; }
        int count = high - low + 1;

        var hash = new HashCode();
        hash.Add(clip);
        hash.Add(texture);
        hash.AddBytes(new ReadOnlySpan<byte>(corners + low, count * sizeof(ImDrawVert)));
        hash.AddBytes(new ReadOnlySpan<byte>(indices, indexCount * sizeof(ushort)));
        int now = hash.ToHashCode() | 1;
        int slot = _used++;
        if (_drawn[slot] == now) return;
        _drawn[slot] = now;

        var item = _items[slot];
        RenderingServer.CanvasItemClear(item); // clipping too
        Texture2D? picture = texture >= 2 && texture - 2 < Pictures.Count ? Pictures[(int)texture - 2] : _font;
        if (picture is null) return; // freed since
        RenderingServer.CanvasItemSetClip(item, true);
        RenderingServer.CanvasItemSetCustomRect(item, true, new Rect2(clip.X, clip.Y, clip.Z - clip.X, clip.W - clip.Y));
        var order = new int[indexCount];
        var points = new Vector2[count];
        var spots = new Vector2[count];
        var colours = new Color[count];
        for (int i = 0; i < indexCount; i++) order[i] = indices[i] - low;
        for (int i = 0; i < count; i++)
        {
            ref var v = ref corners[low + i];
            points[i] = new Vector2(v.pos.X, v.pos.Y);
            spots[i] = new Vector2(v.uv.X, v.uv.Y);
            uint c = v.col;
            colours[i] = new Color((c & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c >> 16 & 0xFF) / 255f, (c >> 24) / 255f);
        }
        RenderingServer.CanvasItemAddTriangleArray(item, order, points, colours, spots, null, null, picture.GetRid());
    }

    // ------------------------------------------------------------------ input

    // Things dragged out of Virindi's own windows onto a plugin's (RynthDefective's item bar).
    private readonly Dictionary<string, (Rect2 Area, bool Accepting, ulong Frame)> _targets = new();
    private readonly Dictionary<string, uint> _dropped = new();

    public uint Dropped(string window, Rect2 area, bool accepting, out bool dragging)
    {
        _targets[window] = (area, accepting, Engine.GetProcessFrames());
        dragging = GetViewport() is { } view && view.GuiIsDragging() && Virindi.Ui.Inventory.InventoryContext.ReadDrag(view.GuiGetDragData()) is not null;
        return _dropped.Remove(window, out uint item) ? item : 0;
    }

    private bool LetGo(InputEventMouseButton b)
    {
        var view = GetViewport();
        if (!Live || !view.GuiIsDragging() || Virindi.Ui.Inventory.InventoryContext.ReadDrag(view.GuiGetDragData()) is not { } drag) return false;
        foreach (var (window, target) in _targets)
        {
            if (!target.Accepting || Engine.GetProcessFrames() - target.Frame > 2 || !target.Area.HasPoint(b.Position * _factor)) continue;
            _dropped[window] = drag.Guid;
            view.GuiCancelDrag(); // the item stays where it was
            return true;
        }
        return false;
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } up && LetGo(up)) { GetViewport().SetInputAsHandled(); return; }
        bool taken = e switch
        {
            InputEventMouseMotion m => Moved(m),
            InputEventMouseButton b => Pressed(b),
            InputEventKey k => Typed(k),
            _ => false,
        };
        if (taken) GetViewport().SetInputAsHandled();
    }

    private bool Moved(InputEventMouseMotion m)
    {
        if (!Live || Input.MouseMode == Input.MouseModeEnum.Captured) return false;
        RynthUi.MouseAt(m.Position.X * _factor, m.Position.Y * _factor);
        // A drag begun in the game stays the game's; hovering a panel hides what is under it from the mouse.
        return _held.Count > 0 || (m.ButtonMask == 0 && RynthUi.WantsMouse);
    }

    private bool Pressed(InputEventMouseButton b)
    {
        int button = b.ButtonIndex switch { MouseButton.Left => 0, MouseButton.Right => 1, MouseButton.Middle => 2, _ => -1 };
        bool wheel = b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;
        if (button < 0 && !wheel) return false;
        if (!b.Pressed) // a press the panels had ends with them, wherever the mouse is now
        {
            if (wheel) return Live && RynthUi.WantsMouse;
            if (!_held.Remove(b.ButtonIndex)) return false;
            RynthUi.MouseButton(button, false);
            return true;
        }
        if (!Live || Input.MouseMode == Input.MouseModeEnum.Captured) return false;
        if (!RynthUi.WantsMouse)
        {
            if (!wheel && RynthUi.WantsText) RynthUi.Unfocus();
            return false;
        }
        if (wheel)
        {
            RynthUi.Wheel(b.ButtonIndex == MouseButton.WheelLeft ? 1 : b.ButtonIndex == MouseButton.WheelRight ? -1 : 0,
                b.ButtonIndex == MouseButton.WheelUp ? 1 : b.ButtonIndex == MouseButton.WheelDown ? -1 : 0);
            return true;
        }
        GetViewport().GuiReleaseFocus(); // Virindi's own text boxes let go, as with a click elsewhere
        _held.Add(b.ButtonIndex);
        RynthUi.MouseButton(button, true);
        return true;
    }

    private bool Typed(InputEventKey k)
    {
        RynthUi.Key(ImGuiKey.ModCtrl, k.CtrlPressed || k is { Keycode: Key.Ctrl, Pressed: true });
        RynthUi.Key(ImGuiKey.ModShift, k.ShiftPressed || k is { Keycode: Key.Shift, Pressed: true });
        RynthUi.Key(ImGuiKey.ModAlt, k.AltPressed || k is { Keycode: Key.Alt, Pressed: true });
        var key = KeyOf(k.Keycode);
        if (!k.Pressed)
        {
            if (!_keys.Remove(key)) return false;
            RynthUi.Key(key, false);
            return true;
        }
        if (!Live) return false;
        if (RynthUi.ChatTyping && !RynthUi.WantsText) { ChatLine(k); return true; }
        if (RynthUi.WantsText)
        {
            if (key != ImGuiKey.None) { _keys.Add(key); RynthUi.Key(key, true); }
            if (k.Unicode >= 32 && !(k.CtrlPressed && !k.AltPressed)) RynthUi.Character_((uint)k.Unicode);
            return true;
        }
        // Enter (or whatever opens chat) types in RynthChat while its panel stands in for Virindi's window.
        if (!k.Echo && RynthUi.ReplacesChat && GetViewport().GuiGetFocusOwner() is null
            && (Keybinds.Matches(k, GameAction.ChatFocus) || (k.Keycode == Key.Slash && !Keybinds.Actions.Any(a => Keybinds.Matches(k, a.Id)))))
        {
            bool slash = k.Keycode == Key.Slash && !Keybinds.Matches(k, GameAction.ChatFocus);
            RynthUi.BeginChat();
            if (slash) RynthUi.ChatCharacter('/');
            return true;
        }
        return false;
    }

    private static void ChatLine(InputEventKey k)
    {
        bool ctrl = k.CtrlPressed, shift = k.ShiftPressed;
        UiChatKey? key = k.Keycode switch
        {
            Key.Enter or Key.KpEnter => UiChatKey.Enter,
            Key.Escape => UiChatKey.Escape,
            Key.Backspace => UiChatKey.Backspace,
            Key.Delete => UiChatKey.Delete,
            Key.Left => UiChatKey.Left,
            Key.Right => UiChatKey.Right,
            Key.Home => UiChatKey.Home,
            Key.End => UiChatKey.End,
            Key.Up => UiChatKey.Up,
            Key.Down => UiChatKey.Down,
            Key.V when ctrl && !k.AltPressed => UiChatKey.Paste,
            Key.Insert when shift => UiChatKey.Paste,
            Key.C when ctrl && !k.AltPressed => UiChatKey.Copy,
            Key.X when ctrl && !k.AltPressed => UiChatKey.Cut,
            Key.A when ctrl && !k.AltPressed => UiChatKey.SelectAll,
            _ => null,
        };
        if (key is { } known) { if (!k.Echo || known is not (UiChatKey.Enter or UiChatKey.Escape)) RynthUi.ChatKey(known, shift, ctrl); }
        else if (k.Unicode is >= 32 and <= 0xFFFF && !(ctrl && !k.AltPressed)) RynthUi.ChatCharacter((char)k.Unicode);
    }

    private static ImGuiKey KeyOf(Key key) => key switch
    {
        >= Key.A and <= Key.Z => ImGuiKey.A + (int)(key - Key.A),
        >= Key.Key0 and <= Key.Key9 => ImGuiKey._0 + (int)(key - Key.Key0),
        Key.Enter => ImGuiKey.Enter,
        Key.KpEnter => ImGuiKey.KeypadEnter,
        Key.Escape => ImGuiKey.Escape,
        Key.Backspace => ImGuiKey.Backspace,
        Key.Delete => ImGuiKey.Delete,
        Key.Insert => ImGuiKey.Insert,
        Key.Tab => ImGuiKey.Tab,
        Key.Space => ImGuiKey.Space,
        Key.Left => ImGuiKey.LeftArrow,
        Key.Right => ImGuiKey.RightArrow,
        Key.Up => ImGuiKey.UpArrow,
        Key.Down => ImGuiKey.DownArrow,
        Key.Home => ImGuiKey.Home,
        Key.End => ImGuiKey.End,
        Key.Pageup => ImGuiKey.PageUp,
        Key.Pagedown => ImGuiKey.PageDown,
        _ => ImGuiKey.None,
    };
}
