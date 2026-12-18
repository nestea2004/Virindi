using AcClient.Core.Messages;
using AcClient.Core.Net;
using Xunit;

namespace AcClient.Core.Tests.Movement;

public class MotionActionTests
{
    [Fact]
    public void Interpreted_motion_state_reads_its_one_shot_actions()
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes((uint)(2 << 7)));      // no flagged fields, two commands
        bytes.AddRange(BitConverter.GetBytes((ushort)0x0057));       // command (wire form)
        bytes.AddRange(BitConverter.GetBytes((ushort)(0x8000 | 5))); // sequence 5, autonomous bit set
        bytes.AddRange(BitConverter.GetBytes(1.5f));
        bytes.AddRange(BitConverter.GetBytes((ushort)0x0058));
        bytes.AddRange(BitConverter.GetBytes((ushort)6));
        bytes.AddRange(BitConverter.GetBytes(1f));

        var r = new PacketReader(bytes.ToArray());
        var state = MovementMessages.ReadInterpretedMotionState(ref r, MotionCommands.StanceFromWire(0x49));

        Assert.Equal(2, state.Actions.Count);
        Assert.Equal(MotionCommands.FromWire(0x0057), state.Actions[0].Command);
        Assert.Equal((ushort)5, state.Actions[0].Sequence);
        Assert.Equal(1.5f, state.Actions[0].Speed);
        Assert.Equal((ushort)6, state.Actions[1].Sequence);
        Assert.Equal(MotionCommands.Ready, state.ForwardCommand);
        Assert.Equal(0, r.Remaining);
    }
}
