using AcClient.Core.Diagnostics;
using AcClient.Core.Messages;
using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Diagnostics;

public class BugReportTests
{
    [Fact]
    public void Logins_and_the_windows_user_are_taken_out()
    {
        string text = new BugReport().Hide("joe", "<user>").Hide(@"C:\Users\joe", "<home>").Hide("$ecret1", "<account>").Hide("", "never")
            .Section("Log", [@"Reading c:\users\JOE\AppData\x.log", "Connecting to play.example as $ecret1...", "joe and joey"]).ToString();
        Assert.Contains(@"Reading <home>\AppData\x.log", text);
        Assert.Contains("as <account>...", text);
        Assert.Contains("<user> and joey", text); // only whole words
        Assert.DoesNotContain("never", text);
    }

    [Fact]
    public void A_part_that_fails_does_not_lose_the_report()
    {
        string text = new BugReport().Try("Broken", () => throw new InvalidOperationException("no world")).Section("After", ["still here"]).ToString();
        Assert.Contains("(not available: InvalidOperationException, no world)", text);
        Assert.Contains("still here", text);
    }

    [Fact]
    public void Reads_the_end_of_a_log_still_being_written_and_never_replaces_a_report()
    {
        string folder = Directory.CreateTempSubdirectory("bug").FullName;
        try
        {
            string log = Path.Combine(folder, "a.log");
            using (var open = new StreamWriter(log) { AutoFlush = true })
            {
                for (int i = 0; i < 100_000; i++) open.WriteLine($"line {i}");
                Assert.Equal(["line 99998", "line 99999"], BugReport.Tail(log, 2));
            }
            Assert.Empty(BugReport.Tail(Path.Combine(folder, "none.log"), 5));

            var at = new DateTime(2026, 12, 30, 9, 35, 12);
            string first = new BugReport().Section("One", []).Save(Path.Combine(folder, "new"), at);
            string second = new BugReport().Section("Two", []).Save(Path.Combine(folder, "new"), at);
            Assert.Equal("bug-2026-12-30-093512.txt", Path.GetFileName(first));
            Assert.NotEqual(first, second);
            Assert.Contains("One", File.ReadAllText(first));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData(ChatMessageType.System, "", null, true)]
    [InlineData(ChatMessageType.Broadcast, "", null, true)]
    [InlineData(ChatMessageType.CombatSelf, "", null, true)]
    [InlineData(ChatMessageType.Speech, "Joe", null, false)]
    [InlineData(ChatMessageType.Tell, "Joe", "Tell", false)]
    [InlineData(ChatMessageType.OutgoingTell, "", null, false)]
    [InlineData(ChatMessageType.System, "Joe", "General", false)]
    public void What_people_say_is_left_out(ChatMessageType type, string sender, string? channel, bool included) =>
        Assert.Equal(included, BugReport.MayInclude(new ChatLine(type, sender, "text", channel)));

    [Theory]
    [InlineData("[Plugins] [BuffChat] pending=1161 type=8 text='[LFG] Joe says, \"selling keys\"'", true)]
    [InlineData("[Plugins] [BuffChat] pending=1161 type=12 text='Joe waves to you.'", true)]
    [InlineData("chat: You tell Joe, \"my secret\"", true)]
    [InlineData("chat: Joe tells you, \"hello\"", true)]
    [InlineData("chat: You think, \"my secret\"", true)]
    [InlineData("[Plugins] [BuffChat] CLEARED pending=1161", false)]
    [InlineData("[Plugins] [Pace] Buff waits: the movement", false)]
    public void Log_lines_that_repeat_chat_are_known(string line, bool chat) => Assert.Equal(chat, BugReport.QuotesChat(line));

    [Fact]
    public void Bug_is_a_command_of_the_client_and_keeps_its_words()
    {
        var c = ChatCommand.Parse("/bug The door is GONE")!;
        Assert.Equal((ChatCommandKind.Local, "bug", "The door is GONE"), (c.Kind, c.Target, c.Text));
        Assert.Equal(ChatCommandKind.Local, ChatCommand.Parse("/bug")!.Kind);
    }
}
