using System.Numerics;
using RynthCore.Engine;

namespace AcClient.Core.Tests.Plugins;

/// <summary>RynthCore's bar and panels, run with no window: their frames are built and their files stay where they are told.</summary>
public class RynthUiTests
{
    [Fact]
    public unsafe void The_bar_and_panels_build_frames_and_keep_their_files_in_the_given_folder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "virindi-rynthui-" + Guid.NewGuid().ToString("N"));
        Exception? failed = null;
        RynthUi.Failed = e => failed = e;
        RynthUi.Plugins = () => [new UiPlugin("RynthChat 1", "OK", false)];
        RynthUi.Start(folder, 1f);
        Assert.True(SpinWait.SpinUntil(() => RynthUi.Frame(new Vector2(1280, 720), 0.016f), 30_000), "no fonts");
        var (pixels, w, h) = RynthUi.FontPicture();
        Assert.Equal(w * h * 4, pixels.Length);

        foreach (string panel in new[] { "Chat", "Status", "Log", "ChatFilters" })
        {
            RynthUi.Toggle(panel);
            RynthUi.Frame(new Vector2(1280, 720), 0.016f);
            RynthUi.Step();
            Assert.True(RynthUi.IsOpen(panel), panel);
        }
        RynthUi.Rescale(1.5f);
        for (int i = 0; i < 5; i++) Assert.True(RynthUi.Frame(new Vector2(1280, 720), 0.016f));

        int batches = 0;
        RynthUi.Draw((clip, corners, count, indices, indexCount, _) =>
        {
            batches++;
            for (int i = 0; i < indexCount; i++) Assert.True(indices[i] < count);
        });
        Assert.True(batches > 4);
        Assert.Null(failed);

        // Typing a chat line: the keys are the panel's until Enter or Escape.
        RynthUi.BeginChat();
        Assert.True(RynthUi.Typing);
        RynthUi.ChatCharacter('a');
        RynthUi.ChatKey(UiChatKey.Escape, false, false);
        Assert.False(RynthUi.Typing);

        string state = Path.Combine(folder, "RynthCore", "panel_state.txt");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(state), 10_000), "the panels' places weren't saved in the folder given");
    }
}
