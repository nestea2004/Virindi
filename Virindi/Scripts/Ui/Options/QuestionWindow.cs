using Godot;

namespace Virindi.Ui.Options;

/// <summary>
/// AC++'s question window (ACUI layouts/windows/question): 400 wide inside the thin frame, a title
/// bar of 40 with the title bold 17 gold and Close when it has a title, the text centered in body
/// text (15 on 21 lines) wrapped at 364, 16 above it and 18 at the sides, then the answer buttons
/// 16 under it, 32 high, 12 apart, centered, 16 above the bottom. Nothing else takes a click until
/// it is answered; Escape or Close answers nothing.
/// </summary>
public partial class QuestionWindow : Control
{
    private const int Inside = 400, TextWidth = 364;
    private readonly PanelContainer _window;

    private readonly bool _modal;
    private readonly ScrollContainer? _scroll;
    private readonly Label _body;

    private QuestionWindow(string title, string text, (string Label, Action? Do)[] answers, bool modal = true)
    {
        _modal = modal;
        Name = "Question";
        Theme = MenuKit.Theme;
        MouseFilter = modal ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore; // modal: the screen under it takes no clicks
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        bool titled = title != "";
        _window = new PanelContainer { CustomMinimumSize = new Vector2(Inside + 8, 0) };
        _window.AddThemeStyleboxOverride("panel", AcuiArt.Window(titled ? AcuiWindowBox.TitleBarHeight : 0, side: 22, bottom: 20));
        AddChild(_window);

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 0);
        _window.AddChild(stack);
        if (titled)
        {
            var bar = new Control { CustomMinimumSize = new Vector2(0, AcuiWindowBox.TitleBarHeight) };
            var label = MenuKit.Shadow(MenuKit.Text(title, MenuKit.Gold, bold: true, size: 17));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            label.OffsetTop = -1;
            bar.AddChild(label);
            var close = AcuiArt.CloseButton();
            close.Position = new Vector2(Inside + 8 - 36 - 22, 7); // 9 from the inside's right, 7 down
            close.Pressed += Cancel;
            bar.AddChild(close);
            stack.AddChild(bar);
        }
        stack.AddChild(new Control { CustomMinimumSize = new Vector2(0, 16) });
        var body = _body = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(TextWidth, 0),
        };
        body.AddThemeConstantOverride("line_spacing", 21 - (int)Math.Ceiling(Palette.Serif.GetHeight(MenuKit.BodySize)));
        if (modal) stack.AddChild(body);
        else
        {
            // A message can be long: it scrolls once it would fill the screen.
            _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            _scroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            AcuiArt.ChainScrollBar(_scroll.GetVScrollBar());
            _scroll.AddChild(body);
            stack.AddChild(_scroll);
        }
        stack.AddChild(new Control { CustomMinimumSize = new Vector2(0, 16) });

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 12);
        foreach (var (label, act) in answers)
            row.AddChild(MenuKit.Button(label, () => { Dismiss(); act?.Invoke(); }));
        stack.AddChild(row);
    }

    /// <summary>
    /// Shows a question over <paramref name="parent"/>'s screen. Each answer runs its action after
    /// the window closes (null: just close).
    /// </summary>
    public static QuestionWindow Ask(Node parent, string title, string text, params (string Label, Action? Do)[] answers)
    {
        var q = new QuestionWindow(title, text, answers);
        parent.AddChild(q);
        return q;
    }

    /// <summary>Shows a message with OK. The rest of the screen stays in use; Enter closes it as well.</summary>
    public static QuestionWindow Tell(Node parent, string text)
    {
        var q = new QuestionWindow("", text.ReplaceLineEndings("\n").Trim(), [("OK", null)], modal: false);
        parent.AddChild(q);
        return q;
    }

    public override void _Ready()
    {
        Virindi.Audio.UiSounds.Play(AcClient.Core.Dat.Sound.SoundType.UiGeneralQuery);
        Callable.From(Centre).CallDeferred();
    }

    private void Centre()
    {
        var view = GetViewportRect().Size;
        if (_scroll is not null) _scroll.CustomMinimumSize = new Vector2(TextWidth + 14, MathF.Min(_body.GetCombinedMinimumSize().Y, view.Y * 0.55f));
        _window.ResetSize();
        _window.Position = ((view - _window.Size) / 2).Round();
    }

    private void Dismiss() => QueueFree();

    /// <summary>Runs when Escape or Close shut the window without an answer.</summary>
    public Action? Dismissed { get; set; }

    /// <summary>Closes the window without running anything (the question went away).</summary>
    public void Close() { if (IsInstanceValid(this)) QueueFree(); }

    private void Cancel()
    {
        Dismiss();
        Dismissed?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (!_modal && Hud.Hud.IsTextField(GetViewport().GuiGetFocusOwner())) return; // typing goes on beside a message
        if (key.Keycode == Key.Escape || (!_modal && key.Keycode is (Key.Enter or Key.KpEnter)))
        {
            Cancel();
            GetViewport().SetInputAsHandled();
        }
    }
}
