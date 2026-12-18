using AcClient.Core.Dat;
using AcClient.Core.Dat.Models;
using AcClient.Core.Messages;
using AcClient.Core.Net;
using AcClient.Core.Tests.Textures;
using AcClient.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace AcClient.Core.Tests.Held;

/// <summary>Items drawn in a hand: the Setup's holding locations and the parent / pickup messages.</summary>
public class HeldItemTests(RetailDatFixture dats, ITestOutputHelper output) : IClassFixture<RetailDatFixture>
{
    [Fact]
    public void Human_models_have_hands_to_hold_things_in()
    {
        if (dats.Portal is null) return;
        foreach (uint id in new uint[] { 0x02000001 }) // the human model
        {
            var setup = Setup.Parse(dats.Portal.Read(id)!);
            output.WriteLine($"0x{id:X8}: " + string.Join(", ", setup.HoldingLocations.Select(h => $"{h.Key}->part {h.Value.Part}")));
            Assert.True(setup.PlacementsComplete);
            foreach (int hand in new[] { 1, 2, 3 }) // right hand, left hand, shield
            {
                Assert.True(setup.HoldingLocations.TryGetValue(hand, out var at), $"0x{id:X8} has no location {hand}");
                Assert.InRange(at.Part, 0, setup.Parts.Count - 1);
                Assert.InRange(at.Frame.Orientation.Length(), 0.9f, 1.1f);
            }
        }
    }

    [Fact]
    public void Parent_event_reads_holder_item_hand_and_placement()
    {
        var w = new PacketWriter();
        w.Write(0x50000001u); w.Write(0x80000002u); w.Write(2u); w.Write(3u);
        w.Write((ushort)1); w.Write((ushort)2);
        var m = new GameMessage(Opcode.ParentEvent, w.ToArray());
        Assert.Equal((0x50000001u, 0x80000002u, 2u, 3u), WorldMessages.ReadParentEvent(m));
    }

    [Fact]
    public void Held_in_hand_needs_a_holder_and_a_hand_and_no_pack()
    {
        var bow = new WorldObject(1) { WielderId = 7, ParentLocation = 2 };
        Assert.True(bow.IsHeldInHand);
        bow.ContainerId = 9;
        Assert.False(bow.IsHeldInHand);
        Assert.False(new WorldObject(2) { WielderId = 7 }.IsHeldInHand); // worn armour: no hand
    }
}
