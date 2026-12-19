using System;
using Godot;
using Virindi.Ui.Hud;
using Virindi.Ui.Options;

namespace Virindi.Ui;

/// <summary>
/// A multi-line text box in the field look, for book pages and inscriptions: wraps, and takes no
/// more than <see cref="MaxCharacters"/>. While it only shows text it never takes the keyboard.
/// </summary>
public partial class NoteEditor : TextEdit
{
    /// <summary>The most it takes; 0 for no limit.</summary>
    public int MaxCharacters { get; set; }

    /// <summary>Raised when the number of characters changes.</summary>
    public event Action<int>? LengthChanged;

    public NoteEditor()
    {
        WrapMode = LineWrappingMode.Boundary;
        AddThemeFontOverride("font", Palette.Serif);
        AddThemeFontSizeOverride("font_size", 15);
        AddThemeColorOverride("font_color", MenuKit.Ink);
        AddThemeColorOverride("font_readonly_color", MenuKit.Ink);
        AddThemeColorOverride("font_placeholder_color", MenuKit.Placeholder);
        AddThemeConstantOverride("line_spacing", 3);
        AddThemeStyleboxOverride("normal", AcuiArt.Nine("input", 11, 8, 11, 8));
        AddThemeStyleboxOverride("read_only", AcuiArt.Nine("list_box", 12));
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        AcuiArt.ChainScrollBar(GetVScrollBar());
        TextChanged += OnTextChanged;
    }

    /// <summary>Whether the player may type in it.</summary>
    public bool Writing
    {
        get => Editable;
        set
        {
            Editable = value;
            FocusMode = value ? FocusModeEnum.All : FocusModeEnum.None;
            if (value && IsInsideTree()) GrabFocus();
        }
    }

    private void OnTextChanged()
    {
        if (MaxCharacters > 0 && Text.Length > MaxCharacters)
        {
            // Too much (typed or pasted): keep what fits, the caret where it was.
            int line = GetCaretLine(), column = GetCaretColumn();
            Text = Text[..MaxCharacters];
            line = Math.Min(line, GetLineCount() - 1);
            SetCaretLine(line);
            SetCaretColumn(Math.Min(column, GetLine(line).Length));
        }
        LengthChanged?.Invoke(Text.Length);
    }
}
