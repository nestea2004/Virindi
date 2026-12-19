using AcClient.Core.Net;
using AcClient.Core.World.Books;
using Xunit;

namespace AcClient.Core.Tests.World.Books;

public class BookTests
{
    private const uint Me = 0x50000001, Other = 0x50000002, Guid = 0x80000010;

    private static PacketWriter Page(PacketWriter w, uint author, string name, bool anyone, string? text)
    {
        w.Write(author).WriteString16L(name).WriteString16L("filler").Write(0xFFFF0002u).Write(text is null ? 0u : 1u).Write(anyone ? 1u : 0u);
        return text is null ? w : w.WriteString16L(text);
    }

    private static PacketWriter Sample(uint guid = Guid)
    {
        var w = new PacketWriter().Write(guid).Write(4).Write(4).Write(20).Write(3);
        Page(w, Me, "Me", false, "First");
        Page(w, Other, "Someone", false, null);
        Page(w, Other, "Someone", true, "Third");
        return w.WriteString16L("To a friend").Write(Other).WriteString16L("Someone");
    }

    private static void Apply(BookState s, uint type, PacketWriter w)
    {
        var r = new PacketReader(w.ToArray());
        Assert.True(s.Apply(type, ref r));
        Assert.Equal(0, r.Rest.Length);
    }

    [Fact]
    public void A_book_opens_with_its_pages_author_and_inscription()
    {
        var s = new BookState();
        var opened = new List<bool>();
        s.Opened += opened.Add;
        Apply(s, BookState.DataEvent, Sample());
        Apply(s, BookState.DataEvent, Sample());
        Assert.Equal([true, false], opened);
        var b = s.Book!;
        Assert.Equal((4, 20, 3), (b.MaxPages, b.MaxCharacters, b.Pages.Count));
        Assert.Equal("First", b.Pages[0].Text);
        Assert.Null(b.Pages[1].Text);
        Assert.Equal(("To a friend", "Someone"), (b.Inscription, b.Author));
        Assert.True(b.HasRoom);
    }

    [Fact]
    public void Only_your_pages_and_open_ones_may_be_edited()
    {
        var s = new BookState();
        Apply(s, BookState.DataEvent, Sample());
        Assert.True(s.Book!.MayEdit(0, Me));
        Assert.False(s.Book.MayEdit(1, Me));
        Assert.True(s.Book.MayEdit(2, Me));
        Assert.False(s.Book.MayEdit(3, Me));
    }

    [Fact]
    public void A_page_sent_later_fills_in()
    {
        var s = new BookState();
        Apply(s, BookState.DataEvent, Sample());
        int arrived = -1;
        s.PageArrived += p => arrived = p;
        Apply(s, BookState.PageEvent, Page(new PacketWriter().Write(Guid).Write(1), Other, "Someone", false, "Second"));
        Assert.Equal(1, arrived);
        Assert.Equal("Second", s.Book!.Pages[1].Text);
    }

    [Fact]
    public void Answers_for_another_book_are_ignored()
    {
        var s = new BookState();
        Apply(s, BookState.DataEvent, Sample());
        var answers = new List<(int, BookChange, bool)>();
        s.Answered += (p, c, ok) => answers.Add((p, c, ok));
        Apply(s, BookState.AddEvent, new PacketWriter().Write(Guid).Write(3).Write(1u));
        Apply(s, BookState.DeleteEvent, new PacketWriter().Write(Guid + 1).Write(0).Write(1u));
        Assert.Equal([(3, BookChange.Added, true)], answers);
    }

    [Fact]
    public void Page_text_is_cut_to_what_a_page_holds()
    {
        var s = new BookState();
        Apply(s, BookState.DataEvent, Sample());
        Assert.Equal("a\nb", s.Book!.Fit("a\r\nb"));
        Assert.Equal(20, s.Book.Fit(new string('x', 50)).Length);
    }

    [Fact]
    public void Writing_a_page_sends_book_page_and_text()
    {
        var r = new PacketReader(BookMessages.WritePage(7, Guid, 2, "Hello").Payload.ToArray());
        Assert.Equal(7u, Skip(ref r));
        Assert.Equal(BookMessages.ModifyAction, r.ReadUInt32());
        Assert.Equal(Guid, r.ReadUInt32());
        Assert.Equal(2, r.ReadInt32());
        Assert.Equal("Hello", r.ReadString16L());
    }

    private static uint Skip(ref PacketReader r) => r.ReadUInt32();
}
