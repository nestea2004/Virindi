using System;
using System.Linq;
using AcClient.Core.World.Books;
using Godot;
using Virindi.Ui.Inventory;

namespace Virindi.Ui.Books;

/// <summary>
/// One book: its name and author, a page at a time, and for books you carry Write, Add page and
/// Tear out. What you write is kept when you save, and also when you close the window on it.
/// </summary>
public partial class BookWindow : FramelessWindow
{
    private const int Width = 440, Height = 540, Side = 18;

    private readonly BookUi _ui;
    private readonly Label _title, _byline, _pageAuthor, _pageNumber, _count;
    private readonly NoteEditor _text;
    private readonly Button _back, _next, _write, _cancel, _add, _tear;
    private int _page;
    private bool _tearing;
    private Book? _writingIn;      // the book being written in, as it was when writing began
    private int _goTo = -1;        // the page to show when the book comes back after a change
    private bool _writeNext;       // a page was just added: start writing on it
    private uint _askedAgain;      // the book asked for again after a change; 0 for none

    public BookWindow(BookUi ui)
    {
        _ui = ui;
        Name = "Book";
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));
        _title = Line(PackArt.Bold, 16, PackArt.Name, new Rect2(Side, 11, Width - 70, 21));
        _byline = Line(PackArt.Regular, 14, PackArt.Dim, new Rect2(Side, 44, Width - 2 * Side, 20));
        _text = new NoteEditor { Position = new Vector2(Side, 70), Size = new Vector2(Width - 2 * Side, 348), Writing = false };
        _text.LengthChanged += _ => ShowCount();
        AddChild(_text);
        _pageAuthor = Line(PackArt.Regular, 14, PackArt.Dim, new Rect2(Side, 422, 260, 20));
        _count = Line(PackArt.Regular, 14, PackArt.Dim, new Rect2(Width - Side - 130, 422, 130, 20), HorizontalAlignment.Right);

        _back = Button("Back", new Rect2(Side, 450, 96, 32), () => TurnTo(_page - 1));
        _pageNumber = Line(PackArt.Regular, 15, PackArt.Ink, new Rect2(Side + 100, 450, Width - 2 * Side - 200, 32), HorizontalAlignment.Center);
        _next = Button("Next", new Rect2(Width - Side - 96, 450, 96, 32), () => TurnTo(_page + 1));

        _write = Button("Write", new Rect2(Side, 490, 128, 32), WritePressed);
        _cancel = Button("Cancel", new Rect2(Side + 138, 490, 128, 32), () => { EndWriting(); Refresh(); });
        _add = Button("Add page", new Rect2(Side + 138, 490, 128, 32), () =>
        {
            if (Book is { } b) _ui.Send?.Invoke(seq => BookMessages.AddPage(seq, b.Guid));
        });
        _tear = Button("Tear out", new Rect2(Side + 276, 490, 128, 32), TearPressed);
    }

    public override void _Draw() => PackArt.DrawFramedBack(this, Size, 36);
    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    private Book? Book => _ui.State.Book;
    private bool Carried => Book is { } b && _ui.IsCarried?.Invoke(b.Guid) == true;
    private bool MayWrite => Book is { } b && Carried && b.MayEdit(_page, _ui.Me?.Invoke() ?? 0);

    /// <summary>The server sent the book: a newly opened one starts at its first page.</summary>
    internal void Arrived(bool fresh)
    {
        bool answer = Book?.Guid == _askedAgain;
        _askedAgain = 0;
        if (answer && !Visible) { _ui.State.Close(); return; } // closed while the server was answering: stay closed
        if (fresh || !Visible) { SaveWriting(); _page = 0; }
        if (_goTo >= 0 && answer) _page = _goTo;
        bool write = _writeNext && answer;
        _goTo = -1;
        _writeNext = false;
        Visible = true;
        MoveToFront();
        Refresh();
        if (write) StartWriting();
    }

    /// <summary>The server's answer to a change: the book is asked for again, so what shows is what was kept.</summary>
    internal void Answered(int page, BookChange change, bool worked)
    {
        if (Book is not { } b || !Visible) return;
        if (change == BookChange.Added && worked) { _goTo = page; _writeNext = true; }
        if (change == BookChange.Removed && worked) _goTo = Math.Max(0, Math.Min(page, b.Pages.Count - 2));
        _askedAgain = b.Guid;
        _ui.Send?.Invoke(seq => BookMessages.Open(seq, b.Guid));
    }

    /// <summary>Closes the window, keeping anything being written.</summary>
    public void Close() => OnClosePressed();

    protected override void OnClosePressed()
    {
        SaveWriting();
        _ui.State.Close();
        base.OnClosePressed();
    }

    private void TurnTo(int page)
    {
        SaveWriting();
        _page = page;
        Refresh();
    }

    internal void Refresh()
    {
        if (Book is not { } b) return;
        _page = Math.Clamp(_page, 0, Math.Max(0, b.Pages.Count - 1));
        _tearing = false;
        string name = _ui.NameOf?.Invoke(b.Guid) ?? "";
        _title.Text = name.Length > 0 ? name : "Book";
        _byline.Text = string.Join("  ·  ", new[] { b.Author.Length > 0 ? $"by {b.Author}" : "", b.Inscription }.Where(t => t.Length > 0));

        var page = b.Pages.Count > 0 ? b.Pages[_page] : null;
        if (page is { Text: null }) { int n = _page; _ui.Send?.Invoke(seq => BookMessages.ReadPage(seq, b.Guid, n)); }
        if (!_text.Writing) _text.Text = page?.Text ?? "";
        _text.PlaceholderText = page is null ? "This book has no pages." : page.Text is null ? "Reading..." : "This page is blank.";
        _pageAuthor.Text = page is { Author.Length: > 0 } && page.Author != b.Author ? $"Written by {page.Author}" : "";
        _pageNumber.Text = page is null ? "" : $"Page {_page + 1} of {b.Pages.Count}";
        Buttons();
    }

    private void Buttons()
    {
        if (Book is not { } b) return;
        bool writing = _text.Writing;
        _back.Disabled = writing || _page <= 0;
        _next.Disabled = writing || _page >= b.Pages.Count - 1;
        _write.Visible = Carried && (writing || b.Pages.Count > 0);
        _write.Text = writing ? "Save" : "Write";
        _write.Disabled = !MayWrite;
        _write.TooltipText = writing ? "Keep what you have written" : MayWrite ? "Write on this page" : "Only its author can change this page";
        _cancel.Visible = writing;
        _cancel.TooltipText = "Leave the page as it was";
        _add.Visible = Carried && !writing;
        _add.Disabled = !b.HasRoom;
        _add.TooltipText = b.HasRoom ? "Add a blank page at the end" : $"It holds no more than {b.MaxPages} pages";
        _tear.Visible = Carried && !writing && b.Pages.Count > 0;
        _tear.Disabled = !MayWrite;
        _tear.Text = _tearing ? "Are you sure?" : "Tear out";
        _tear.TooltipText = MayWrite ? "Remove this page for good (press twice)" : "Only its author can remove this page";
        ShowCount();
    }

    private void ShowCount() =>
        _count.Text = _text.Writing && Book is { MaxCharacters: > 0 } b ? $"{_text.Text.Length:N0} / {b.MaxCharacters:N0}" : "";

    private void WritePressed()
    {
        if (_text.Writing) { SaveWriting(); Refresh(); }
        else StartWriting();
    }

    /// <summary>Starts writing on the page shown, when you may.</summary>
    public void StartWriting()
    {
        if (_text.Writing || !MayWrite || Book is not { } b || b.Pages[_page].Text is null) return;
        _writingIn = b;
        _text.MaxCharacters = b.MaxCharacters;
        _text.Writing = true;
        Buttons();
    }

    /// <summary>Sends the page being written when it changed, and shows it at once.</summary>
    private void SaveWriting()
    {
        var b = _writingIn;
        if (!_text.Writing || b is null) return;
        EndWriting();
        int page = _page;
        string text = b.Fit(_text.Text);
        if (page >= b.Pages.Count || text == b.Pages[page].Text) return;
        _ui.Send?.Invoke(seq => BookMessages.WritePage(seq, b.Guid, page, text));
        if (Book?.Guid == b.Guid) _ui.State.ShowWritten(page, text);
    }

    private void EndWriting()
    {
        if (_text.HasFocus()) _text.ReleaseFocus();
        _text.Writing = false;
        _writingIn = null;
    }

    private void TearPressed()
    {
        if (!_tearing) { _tearing = true; Buttons(); return; }
        int page = _page;
        _tearing = false;
        if (Book is { } b) _ui.Send?.Invoke(seq => BookMessages.DeletePage(seq, b.Guid, page));
        Buttons();
    }

    private Label Line(Font font, int size, Color colour, Rect2 at, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = PackArt.Text("", font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        label.HorizontalAlignment = align;
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(label);
        return label;
    }

    private Button Button(string text, Rect2 at, Action pressed)
    {
        var b = PackArt.RedButton(text, at.Size);
        b.Position = at.Position;
        b.Pressed += pressed;
        AddChild(b);
        return b;
    }
}
