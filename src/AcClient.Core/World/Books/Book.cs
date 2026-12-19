using AcClient.Core.Messages;
using AcClient.Core.Net;

namespace AcClient.Core.World.Books;

/// <summary>One page of a book. <see cref="Text"/> is null until the server sends it.</summary>
public sealed record BookPage(uint AuthorId, string Author, bool AnyoneMayEdit, string? Text);

/// <summary>A book, parchment or sign as the server describes it when it is read.</summary>
public sealed record Book(uint Guid, int MaxPages, int MaxCharacters, IReadOnlyList<BookPage> Pages, string Inscription, uint AuthorId, string Author)
{
    /// <summary>True when <paramref name="player"/> may change or tear out a page: their own, or one open to anyone (the server's rule).</summary>
    public bool MayEdit(int page, uint player) =>
        page >= 0 && page < Pages.Count && (Pages[page].AnyoneMayEdit || (player != 0 && Pages[page].AuthorId == player));

    public bool HasRoom => Pages.Count < MaxPages;

    /// <summary>The page's text as it can be kept: no longer than a page holds, with plain line breaks.</summary>
    public string Fit(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return MaxCharacters > 0 && text.Length > MaxCharacters ? text[..MaxCharacters] : text;
    }
}

/// <summary>The book being read, from the server's book events.</summary>
public sealed class BookState
{
    public const uint DataEvent = 0x00B4, ModifyEvent = 0x00B5, AddEvent = 0x00B6, DeleteEvent = 0x00B7, PageEvent = 0x00B8;

    public Book? Book { get; private set; }

    /// <summary>A book was opened (or sent again): true when it isn't the one that was already shown.</summary>
    public event Action<bool>? Opened;
    /// <summary>A page's text arrived.</summary>
    public event Action<int>? PageArrived;
    /// <summary>A page was added, changed or torn out, or the server refused: (page, what, worked). Ask for the book again.</summary>
    public event Action<int, BookChange, bool>? Answered;

    public static bool Handles(uint eventType) => eventType is >= DataEvent and <= PageEvent;

    /// <summary>Applies one game event; false when it isn't about books.</summary>
    public bool Apply(uint eventType, ref PacketReader r)
    {
        switch (eventType)
        {
            case DataEvent:
                var book = ReadBook(ref r);
                bool fresh = Book?.Guid != book.Guid;
                Book = book;
                Opened?.Invoke(fresh);
                return true;
            case PageEvent:
            {
                uint guid = r.ReadUInt32();
                int index = r.ReadInt32();
                var page = ReadPage(ref r);
                if (Book is { } b && b.Guid == guid && index >= 0 && index < b.Pages.Count)
                {
                    var pages = b.Pages.ToArray();
                    pages[index] = page;
                    Book = b with { Pages = pages };
                    PageArrived?.Invoke(index);
                }
                return true;
            }
            case ModifyEvent or AddEvent or DeleteEvent:
            {
                uint guid = r.ReadUInt32();
                int index = r.ReadInt32();
                bool worked = r.ReadUInt32() != 0;
                if (Book?.Guid == guid)
                    Answered?.Invoke(index, eventType == AddEvent ? BookChange.Added : eventType == DeleteEvent ? BookChange.Removed : BookChange.Written, worked);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>Shows a page as just written, ahead of the server's answer.</summary>
    public void ShowWritten(int page, string text)
    {
        if (Book is not { } b || page < 0 || page >= b.Pages.Count) return;
        var pages = b.Pages.ToArray();
        pages[page] = pages[page] with { Text = text };
        Book = b with { Pages = pages };
    }

    /// <summary>Forgets the book (its window closed), so opening it again starts at its first page.</summary>
    public void Close() => Book = null;

    private static Book ReadBook(ref PacketReader r)
    {
        uint guid = r.ReadUInt32();
        int maxPages = r.ReadInt32();
        r.ReadInt32(); // the page count again; ACE repeats the maximum here, so the list's own count is used
        int maxCharacters = r.ReadInt32();
        int count = r.ReadInt32();
        var pages = new List<BookPage>();
        for (int i = 0; i < count; i++) pages.Add(ReadPage(ref r));
        string inscription = r.ReadString16L();
        uint authorId = r.ReadUInt32();
        return new Book(guid, maxPages, maxCharacters, pages, inscription, authorId, r.ReadString16L());
    }

    private static BookPage ReadPage(ref PacketReader r)
    {
        uint author = r.ReadUInt32();
        string name = r.ReadString16L();
        r.ReadString16L(); // the author's account: filler for players, and never shown
        uint flags = r.ReadUInt32();
        bool hasText = false, anyone = false;
        if (flags >> 16 == 0xFFFF) // the newer layout: two more flags
        {
            hasText = r.ReadUInt32() != 0;
            anyone = r.ReadUInt32() != 0;
        }
        else hasText = flags != 0;
        return new BookPage(author, name, anyone, hasText ? r.ReadString16L() : null);
    }
}

public enum BookChange { Added, Written, Removed }

/// <summary>The book game actions. Pages count from 0.</summary>
public static class BookMessages
{
    public const uint OpenAction = 0x00AA, ModifyAction = 0x00AB, AddAction = 0x00AC, DeleteAction = 0x00AD, PageAction = 0x00AE;

    /// <summary>Asks for a carried book again (a book lying in the world is used instead).</summary>
    public static GameMessage Open(uint seq, uint book) => Action(seq, OpenAction, w => w.Write(book));
    public static GameMessage AddPage(uint seq, uint book) => Action(seq, AddAction, w => w.Write(book));
    public static GameMessage DeletePage(uint seq, uint book, int page) => Action(seq, DeleteAction, w => w.Write(book).Write(page));
    public static GameMessage ReadPage(uint seq, uint book, int page) => Action(seq, PageAction, w => w.Write(book).Write(page));
    public static GameMessage WritePage(uint seq, uint book, int page, string text) =>
        Action(seq, ModifyAction, w => w.Write(book).Write(page).WriteString16L(text));

    private static GameMessage Action(uint seq, uint type, Action<PacketWriter> body) => ClientMessages.GameAction(seq, (GameActionType)type, body);
}
