using Godot;

namespace Virindi.Ui;

/// <summary>
/// Asks before a character is deleted: names it, says what is lost, and only lets Delete be
/// pressed once DELETE has been typed. Escape or Cancel leaves the character alone.
/// </summary>
public partial class DeleteCharacterWindow : Control
{
    private const string Word = "DELETE";
    private readonly string _character, _about;
    private bool _answered;

    /// <summary>True to delete, false to leave it; raised once.</summary>
    public event Action<bool>? Answered;

    public DeleteCharacterWindow(string character, string about)
    {
        _character = character;
        _about = about;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop; // nothing behind it can be clicked
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.6f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var middle = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        middle.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(middle);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(480, 0) };
        panel.AddThemeStyleboxOverride("panel", AcuiArt.Window(side: 22, bottom: 18));
        middle.AddChild(panel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 10);
        panel.AddChild(stack);
        stack.AddChild(Palette.TitleRow("Delete Character", out _, 19));

        var name = Line(_character, 28, Palette.TitleGold);
        name.AddThemeFontOverride("font", Palette.SerifBold);
        stack.AddChild(name);
        if (_about != "") stack.AddChild(Line(_about, 15, Palette.Text));
        stack.AddChild(AcuiArt.Rule());
        stack.AddChild(Line("You can restore the character from this screen for a while: an hour, unless this server changed it. After that it is gone for good, with everything it carries.", 15, Palette.Text));
        stack.AddChild(Line("Its house and its place in an allegiance are lost right away, and restoring it does not bring them back.", 15, Palette.Text));
        stack.AddChild(Line($"Type {Word} to delete {_character}.", 15, Palette.TitleGold));

        var typed = new LineEdit { Alignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(0, 38), MaxLength = 12 };
        stack.AddChild(typed);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 14);
        stack.AddChild(buttons);
        var delete = new Button { Text = "Delete", CustomMinimumSize = new Vector2(150, 40), Disabled = true };
        var cancel = new Button { Text = "Cancel", CustomMinimumSize = new Vector2(150, 40) };
        buttons.AddChild(delete);
        buttons.AddChild(cancel);

        typed.TextChanged += text => delete.Disabled = !Matches(text);
        typed.TextSubmitted += text => { if (Matches(text)) Confirm(); };
        delete.Pressed += Confirm;
        cancel.Pressed += () => Answer(false);
        typed.GrabFocus();
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        Answer(false);
    }

    public void Confirm() => Answer(true);

    private static bool Matches(string text) => text.Trim().Equals(Word, StringComparison.OrdinalIgnoreCase);

    private void Answer(bool yes)
    {
        if (_answered) return;
        _answered = true;
        Answered?.Invoke(yes);
    }

    private static Label Line(string text, int size, Color colour)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        return label;
    }
}
