using AcClient.Core.Dat;
using AcClient.Core.Net;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Tests.Quests;

public class ContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private static void Tracker(PacketWriter w, uint id, uint stage, double done = 0, double repeats = 0)
    {
        w.Write(0u); w.Write(id); w.Write(stage); w.Write(done); w.Write(repeats);
    }

    private static bool Apply(ContractBook book, uint type, Action<PacketWriter> body)
    {
        var w = new PacketWriter();
        body(w);
        var r = new PacketReader(w.ToArray());
        bool took = book.Apply(type, ref r, Now);
        if (took) Assert.Equal(0, r.Remaining);
        return took;
    }

    [Fact]
    public void The_table_updates_and_removals_keep_the_book_right()
    {
        var book = new ContractBook();
        int changes = 0;
        book.Changed += () => changes++;
        Assert.True(Apply(book, ContractBook.TableEvent, w =>
        {
            w.Write((ushort)2); w.Write((ushort)32);
            w.Write(5u); Tracker(w, 5, 1);
            w.Write(9u); Tracker(w, 9, 3, 0, 3600);
        }));
        Assert.Equal([5u, 9u], book.All.Keys.Order());
        Assert.Equal(Now.AddHours(1), book.All[9].RepeatsAt);
        Assert.Null(book.All[9].DoneAt);

        Assert.True(Apply(book, ContractBook.TrackerEvent, w => { Tracker(w, 5, 4 + 7); w.Write(0u); w.Write(1u); }));
        Assert.Equal(7, book.All[5].Count);
        Assert.True(Apply(book, ContractBook.TrackerEvent, w => { Tracker(w, 5, 1); w.Write(1u); w.Write(0u); }));
        Assert.Equal([9u], book.All.Keys);
        Assert.Equal(3, changes);
        Assert.False(Apply(book, 0x02BD, w => w.Write(1u)));
    }

    [Theory]
    [InlineData(1u, null, 20, ContractStatus.NotStarted)]
    [InlineData(2u, null, 20, ContractStatus.InProgress)]
    [InlineData(23u, null, 20, ContractStatus.InProgress)]
    [InlineData(24u, null, 20, ContractStatus.ReadyToHandIn)]
    [InlineData(24u, null, null, ContractStatus.InProgress)]
    [InlineData(3u, 60, 20, ContractStatus.Waiting)]
    [InlineData(3u, -60, 20, ContractStatus.NotStarted)]
    [InlineData(3u, null, 20, ContractStatus.Done)]
    public void Status_follows_the_stage_the_count_and_the_timer(uint stage, int? repeatsIn, int? needed, ContractStatus expected) =>
        Assert.Equal(expected, new HeldContract(1, stage, null, repeatsIn is { } s ? Now.AddSeconds(s) : null).StatusAt(Now, needed));

    [Fact]
    public void A_count_reads_as_the_contract_writes_it()
    {
        var info = new ContractInfo(1, "", "", "%d/30 Reedsharks", "", "", null, null, null);
        Assert.Equal(30, info.Needed);
        Assert.Equal("12/30 Reedsharks", info.Progress(12));
        Assert.Null((info with { ProgressText = "" }).Progress(3));
    }

    [Fact]
    public void Tracked_contracts_are_saved_with_the_journal()
    {
        var log = new QuestLog();
        log.SetContractTracked(57, true);
        Assert.Equal([57u], QuestLog.FromJson(log.ToJson()).TrackedContracts);
        Assert.Empty(QuestLog.FromJson("""{"Quests":[],"Conversations":{},"EverRefreshed":true}""").TrackedContracts);
    }

    [Fact]
    public void The_game_files_describe_every_contract()
    {
        string file = TestDats.File("client_portal.dat");
        if (!File.Exists(file)) return;
        using var portal = new DatDatabase(file);
        var all = ContractTable.Load(portal);
        Assert.Equal(322, all.Count);
        Assert.All(all.Values, c => Assert.NotEmpty(c.Name));
        Assert.Contains(all.Values, c => c.Needed is > 0 && c.Start is not null);
    }
}
