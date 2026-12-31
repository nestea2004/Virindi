using Godot;

namespace Virindi.Ui.Hud;

/// <summary>
/// A chat window's bottom row, as AC++ has it: the box that says where chat goes, the line to type
/// in, and Send. Enter sends, Escape closes, Up and Down recall sent lines.
/// </summary>
public partial class ChatInput : HBoxContainer
{
    private const int SentLimit = 50;

    private readonly List<string> _sent = new();
    private readonly LineEdit _line;
    private readonly Button _destinationBox;
    private int _destination;
    private int _sentCursor = -1;

    public ChatInput(string placeholder)
    {
        AddThemeConstantOverride("separation", 2);
        _destinationBox = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 32) };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            _destinationBox.AddThemeStyleboxOverride(state, AcuiArt.Nine("input", 10, 6, 24, 6));
        Letter(_destinationBox);
        _destinationBox.Draw += DrawDestinationArrow;
        _destinationBox.Pressed += ShowDestinations;
        AddChild(_destinationBox);

        _line = new LineEdit { PlaceholderText = placeholder, CustomMinimumSize = new Vector2(0, 32), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _line.AddThemeStyleboxOverride("normal", AcuiArt.Nine("input", 10, 6, 10, 6));
        _line.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _line.TextSubmitted += Submit;
        _line.GuiInput += InputKey;
        AddChild(_line);

        var send = new Button { Text = "Send", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(96, 32) };
        Letter(send);
        send.Pressed += () => Submit(_line.Text);
        AddChild(send);
        Destination = 0;
        ApplyTextSize();
    }

    /// <summary>A line to send, with the command of where it goes already in front of it.</summary>
    public event Action<string>? Sent;
    /// <summary>PageUp (-1) or PageDown (1).</summary>
    public event Action<int>? Paged;

    /// <summary>True while it is being typed in.</summary>
    public bool IsTyping => _line.HasFocus();

    public bool IsEmpty => _line.Text == "";

    /// <summary>Which of the destinations plain lines go to.</summary>
    public int Destination
    {
        get => _destination;
        set
        {
            _destination = value >= 0 && value < Destinations.Length ? value : 0;
            var (shortName, name, _) = Destinations[_destination];
            _destinationBox.Text = shortName;
            _destinationBox.TooltipText = $"Chat goes to: {name}. Click to change.";
            float width = Palette.Serif.GetStringSize(shortName, HorizontalAlignment.Left, -1, 15).X;
            _destinationBox.CustomMinimumSize = new Vector2(MathF.Ceiling(width) + 10 + 24, 32);
        }
    }

    /// <summary>Takes the keyboard, with <paramref name="text"/> typed already.</summary>
    public void Open(string text)
    {
        _line.GrabFocus();
        _line.Edit();
        if (text == "") return;
        _line.Text = text;
        _line.CaretColumn = text.Length;
    }

    /// <summary>What you type, as large as its box allows.</summary>
    public void ApplyTextSize()
    {
        int size = GameSettings.Current.ChatTextSize;
        if (size == GameSettings.DefaultChatTextSize) _line.RemoveThemeFontSizeOverride("font_size");
        else _line.AddThemeFontSizeOverride("font_size", Math.Min(size, 18));
    }

    private static void Letter(Button button)
    {
        button.AddThemeFontOverride("font", Palette.Serif);
        button.AddThemeFontSizeOverride("font_size", 15);
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(c, Palette.Ink);
        button.AddThemeConstantOverride("outline_size", 0);
        button.AddThemeColorOverride("font_shadow_color", Colors.Black);
        button.AddThemeConstantOverride("shadow_offset_y", 1);
    }

    private void Submit(string text)
    {
        _line.Clear();
        _line.ReleaseFocus();
        _sentCursor = -1;
        text = text.Trim();
        if (text == "") return;

        if (!text.StartsWith('/') && !text.StartsWith('@') && Destinations[_destination].Prefix is { Length: > 0 } prefix)
            text = prefix + " " + text;
        _sent.Remove(text);
        _sent.Add(text);
        if (_sent.Count > SentLimit) _sent.RemoveAt(0);
        Sent?.Invoke(text);
    }

    private void InputKey(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                _line.ReleaseFocus();
                break;
            case Key.Up when _sent.Count > 0:
                _sentCursor = _sentCursor < 0 ? _sent.Count - 1 : Math.Max(0, _sentCursor - 1);
                Recall();
                break;
            case Key.Down when _sentCursor >= 0:
                _sentCursor++;
                if (_sentCursor >= _sent.Count) { _sentCursor = -1; _line.Clear(); }
                else Recall();
                break;
            case Key.Pageup:
                Paged?.Invoke(-1);
                break;
            case Key.Pagedown:
                Paged?.Invoke(1);
                break;
            default:
                return;
        }
        _line.AcceptEvent();
    }

    private void Recall()
    {
        _line.Text = _sent[_sentCursor];
        _line.CaretColumn = _line.Text.Length;
    }

    // ------------------------------------------------------------------ where it goes

    /// <summary>The box's destinations: AC++'s short names and the command each line is sent with.</summary>
    private static readonly (string Short, string Name, string Prefix)[] Destinations =
    [
        ("Chat", "Say", ""), ("Fell", "Fellowship", "/f"), ("Alg", "Allegiance", "/a"), ("Pat", "Patron", "/p"),
        ("Vas", "Vassals", "/v"), ("Mon", "Monarch", "/m"), ("Cov", "Co-Vassals", "/c"), ("Gen", "General", "/general"),
        ("Trade", "Trade", "/trade"), ("LFG", "Looking for Group", "/lfg"), ("RP", "Roleplay", "/roleplay"),
        ("Soc", "Society", "/society"), ("Olth", "Olthoi", "/olthoi"), ("Tell", "Reply to Last Tell", "/r"),
    ];

    /// <summary>The box's gold arrow pointing right (#E0C77E), 6 wide and 11 high.</summary>
    private void DrawDestinationArrow()
    {
        var box = _destinationBox;
        float x = box.Size.X - 16, y = MathF.Round(box.Size.Y / 2) - 5;
        var gold = Color.FromHtml("#E0C77E");
        for (int i = 0; i < 6; i++) box.DrawRect(new Rect2(x + i, y + i, 1, 11 - 2 * i), gold);
    }

    private void ShowDestinations()
    {
        var menu = new PopupMenu();
        menu.AddThemeFontOverride("font", Palette.Serif);
        menu.AddThemeFontSizeOverride("font_size", 15);
        for (int i = 0; i < Destinations.Length; i++)
        {
            menu.AddRadioCheckItem(Destinations[i].Name, i);
            menu.SetItemChecked(i, i == _destination);
        }
        menu.IdPressed += id => Destination = (int)id;
        menu.PopupHide += () => menu.QueueFree();
        AddChild(menu);
        var at = _destinationBox.GetScreenPosition();
        menu.Popup(new Rect2I((int)at.X, (int)(at.Y - 8), 0, 0));
        menu.Position = new Vector2I((int)at.X, (int)(at.Y - menu.Size.Y - 2));
    }
}
