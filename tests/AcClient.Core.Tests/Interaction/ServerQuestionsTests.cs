using AcClient.Core.Net;
using AcClient.Core.World.Interaction;

namespace AcClient.Core.Tests.Interaction;

/// <summary>The server's yes/no questions: reading them, their wording, and when they close.</summary>
public class ServerQuestionsTests
{
    private static ServerQuestion Read(uint kind, uint context, string text)
    {
        var w = new PacketWriter();
        w.Write(kind).Write(context);
        w.Write((ushort)text.Length);
        w.Write(System.Text.Encoding.Latin1.GetBytes(text));
        for (int i = 0; i < (4 - (2 + text.Length) % 4) % 4; i++) w.Write((byte)0);
        var r = new PacketReader(w.ToArray());
        return ServerQuestions.Read(ref r);
    }

    [Fact]
    public void A_craft_question_reads_with_its_chance()
    {
        var q = Read(5, 9, "You determine that you have a 67 percent chance to succeed.");
        Assert.Equal((QuestionKind.Craft, 9u), (q.Kind, q.Context));
        Assert.Equal(67, q.Chance);
        Assert.Equal(33.5, Read(5, 1, "You determine that you have a 33.5 percent chance to succeed.").Chance);
        Assert.Null(Read(7, 1, "Do you want to enter the arena?").Chance);
    }

    [Fact]
    public void Names_alone_are_worded_into_a_question()
    {
        Assert.Equal("Bob has invited you to join a fellowship. Accept?", Read(4, 1, "Bob").Prompt);
        Assert.Equal("Sue wants to swear allegiance to you. Accept?", Read(1, 1, "Sue").Prompt);
        Assert.Equal("Do you want to enter the arena?", Read(7, 1, "Do you want to enter the arena?").Prompt);
        Assert.Equal("Are you sure?", Read(7, 1, "").Prompt);
    }

    [Fact]
    public void The_crafting_question_option_is_set_by_number()
    {
        var m = AcClient.Core.World.Character.CharacterOptions.SetSingle(42, AcClient.Core.World.Character.CharacterOptions.UseCraftingChanceOfSuccessDialog, true);
        Assert.Equal(AcClient.Core.Messages.Opcode.GameAction, m.Opcode);
        var r = m.Reader();
        Assert.Equal(42u, r.ReadUInt32());     // sequence
        Assert.Equal((0x0005u, 0x1Au, 1u), (r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32()));
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void A_question_stays_open_until_answered_or_withdrawn()
    {
        var questions = new ServerQuestions();
        var closed = new List<ServerQuestion>();
        questions.Closed += closed.Add;
        var craft = new ServerQuestion(QuestionKind.Craft, 3, "x", Tool: 1, Target: 2);
        var invite = new ServerQuestion(QuestionKind.Fellowship, 4, "Bob");
        questions.Ask(craft);
        questions.Ask(invite);
        Assert.True(questions.IsOpen(craft));

        Assert.Equal(craft, questions.Close(5, 3)); // answered
        Assert.False(questions.IsOpen(craft));
        Assert.Null(questions.Close(5, 3)); // only once
        Assert.Equal(new[] { craft }, closed);

        // A new question with the same kind and context replaces the old one.
        var again = invite with { Text = "Sue" };
        questions.Ask(again);
        Assert.Equal(new[] { craft, invite }, closed);
        Assert.Equal(new[] { again }, questions.Open);

        questions.Clear();
        Assert.Empty(questions.Open);
        Assert.Equal(again, closed[^1]);
    }
}
