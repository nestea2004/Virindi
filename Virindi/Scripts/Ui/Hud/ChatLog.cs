using AcClient.Core.Messages;
using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Social;

namespace Virindi.Ui.Hud;

/// <summary>A line as the chat keeps it: when it came and what it is about.</summary>
public sealed record ChatEntry(ChatLine Line, DateTime Time, ChatCategory Category);

/// <summary>
/// The scrolling lines of a chat window, in the chosen text size: the lines of the shared history
/// that pass its filter, with names to click for a tell and items to click for a look.
/// </summary>
public partial class ChatLog : RichTextLabel
{
    /// <summary>How many lines the chat keeps.</summary>
    public const int HistoryLimit = 1000;
    /// <summary>How far past the limit the shown lines may grow before they are written anew from the history.</summary>
    private const int TrimSlack = 100;
    private const string ItemMeta = "item:";
    private static readonly Color ItemLink = new(0.55f, 0.80f, 1f);

    private readonly IReadOnlyCollection<ChatEntry> _history;
    private int _written;
    private bool _timestamps;
    private ChatCategory _mask = ChatCategory.All;

    public ChatLog(IReadOnlyCollection<ChatEntry> history)
    {
        _history = history;
        ScrollFollowing = true;
        SelectionEnabled = true;
        FocusMode = FocusModeEnum.None;
        MetaUnderlined = false;
        AddThemeFontOverride("normal_font", ThemeDB.FallbackFont);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 2);
        AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = 4, ContentMarginTop = 2, ContentMarginRight = 2 });
        MetaClicked += meta =>
        {
            string m = meta.AsString();
            if (m.StartsWith(ItemMeta) && uint.TryParse(m[ItemMeta.Length..], out uint item)) ItemClicked?.Invoke(item);
            else NameClicked?.Invoke(m);
        };
        AcuiArt.ChainScrollBar(GetVScrollBar());
        ApplyTextSize();
    }

    /// <summary>An item's name was clicked in a summary line (its guid).</summary>
    public event Action<uint>? ItemClicked;
    /// <summary>Somebody's name was clicked.</summary>
    public event Action<string>? NameClicked;

    /// <summary>What kinds of lines are shown.</summary>
    public ChatCategory Mask
    {
        get => _mask;
        set { _mask = value; Rebuild(); }
    }

    public bool Timestamps
    {
        get => _timestamps;
        set { if (_timestamps != value) { _timestamps = value; Rebuild(); } }
    }

    /// <summary>A line was added to the history; false when the filter leaves it out.</summary>
    public bool Append(ChatEntry entry)
    {
        if ((_mask & entry.Category) == 0) return false;
        if (_written >= HistoryLimit + TrimSlack) Rebuild();
        else Write(entry);
        return true;
    }

    /// <summary>Writes every line of the history that passes the filter.</summary>
    public void Rebuild()
    {
        Clear();
        _written = 0;
        foreach (var entry in _history)
            if ((_mask & entry.Category) != 0) Write(entry);
    }

    public void Scroll(int pages) => GetVScrollBar().Value += pages * Size.Y * 0.9f;

    /// <summary>The lines in the chosen size, spaced as AC++ draws the game's font (16 on 21-pixel lines).</summary>
    public void ApplyTextSize()
    {
        int size = GameSettings.Current.ChatTextSize, lineHeight = (int)MathF.Round(size * 21 / 16f);
        AddThemeFontSizeOverride("normal_font_size", size);
        AddThemeConstantOverride("line_separation", Math.Max(0, lineHeight - (int)Math.Ceiling(ThemeDB.FallbackFont.GetHeight(size))));
    }

    private void Write(ChatEntry entry)
    {
        if (_written > 0) Newline();
        if (_timestamps)
        {
            PushColor(ChatStyle.Timestamp);
            AddText($"[{entry.Time:HH:mm}] ");
            Pop();
        }
        PushColor(ChatStyle.Of(entry.Line, entry.Category));
        if (entry.Line is { Item: { } item, ItemName: { Length: > 0 } itemName } && entry.Line.Text.StartsWith(itemName))
        {
            // An item summary: the name is a link that opens the item's inspect window.
            PushColor(ItemLink);
            PushMeta(ItemMeta + item, MetaUnderline.OnHover, "Inspect");
            AddText(itemName);
            Pop();
            Pop();
            AddText(entry.Line.Text[itemName.Length..]);
            Pop();
            _written++;
            return;
        }
        var (before, name, after) = ChatStyle.Parts(entry.Line);
        AddText(before);
        if (name != "")
        {
            PushMeta(name, MetaUnderline.OnHover, $"Send {name} a tell");
            AddText(name);
            Pop();
        }
        AddText(after);
        Pop();
        _written++;
    }
}
