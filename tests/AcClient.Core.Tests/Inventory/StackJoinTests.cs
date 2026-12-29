using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Xunit;

namespace AcClient.Core.Tests.Inventory;

public class StackJoinTests
{
    private readonly List<WorldObject> _items = new();
    private readonly List<(uint From, uint To, int Amount)> _asked = new();

    private void Item(uint guid, uint kind, int count, int max = 100) =>
        _items.Add(new WorldObject(guid) { Name = $"Kind {kind}", WeenieClassId = kind, Details = { StackSize = count, MaxStackSize = max } });

    private int[] Counts(uint kind) => _items.Where(o => o.WeenieClassId == kind).Select(o => o.Details.StackSize!.Value).OrderDescending().ToArray();

    private void Answer(uint from, uint to, int amount)
    {
        WorldObject a = _items.Single(o => o.Guid == from), b = _items.Single(o => o.Guid == to);
        // What the server insists on.
        Assert.Equal(a.WeenieClassId, b.WeenieClassId);
        Assert.InRange(amount, 1, a.Details.StackSize!.Value);
        Assert.True(b.Details.StackSize + amount <= b.Details.MaxStackSize);
        b.Details.StackSize += amount;
        a.Details.StackSize -= amount;
        if (a.Details.StackSize == 0) _items.Remove(a);
    }

    private void Run(StackJoin join, Func<uint, bool>? refuses = null)
    {
        join.Start();
        for (int i = 0; i < 1000 && join.Running; i++)
        {
            int before = _asked.Count;
            join.Step(0.1);
            if (_asked.Count > before && refuses?.Invoke(_asked[^1].From) != true) Answer(_asked[^1].From, _asked[^1].To, _asked[^1].Amount);
        }
        Assert.False(join.Running);
    }

    private StackJoin New() => new(() => _items, (from, to, amount) => _asked.Add((from, to, amount)));

    [Fact]
    public void Joins_everything_into_as_few_stacks_as_it_can()
    {
        Item(1, 7, 12); Item(2, 7, 70); Item(3, 8, 5); Item(4, 7, 31); Item(5, 7, 100); Item(6, 7, 9); Item(7, 8, 6); Item(8, 9, 1, 1); Item(9, 9, 1, 1);
        var join = New();
        var into = new Dictionary<uint, uint>();
        join.Joined += (gone, to) => into[gone] = to;
        Run(join);
        // Every stack that went is told of, with where it went.
        Assert.Equal([1u, 3u, 6u], into.Keys.Order());
        Assert.Equal(7u, into[3]);
        Assert.Equal([100, 100, 22], Counts(7));
        Assert.Equal([11], Counts(8));
        Assert.Equal([1, 1], Counts(9)); // doesn't stack
        Assert.Null(StackJoin.Next(_items));
    }

    [Fact]
    public void Waits_for_each_answer()
    {
        Item(1, 7, 10); Item(2, 7, 20); Item(3, 7, 30);
        var join = New();
        join.Start();
        for (int i = 0; i < 10; i++) join.Step(0.1);
        Assert.Equal([(1u, 3u, 10)], _asked);
        // Half the answer isn't one: the stack is gone but the other hasn't grown yet.
        _items.RemoveAll(o => o.Guid == 1);
        join.Step(0.1);
        Assert.Single(_asked);
        _items.Single(o => o.Guid == 3).Details.StackSize = 40;
        join.Step(0.1);
        Assert.Equal((2u, 3u, 20), _asked[^1]);
    }

    [Fact]
    public void A_refused_stack_is_left_and_the_rest_joined()
    {
        Item(1, 7, 10); Item(2, 7, 20); Item(3, 7, 30);
        Run(New(), refuses: from => from == 1);
        Assert.Equal([50, 10], Counts(7));
        Assert.Equal(1, _asked.Count(a => a.From == 1));
    }
}
