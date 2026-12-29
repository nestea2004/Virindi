using AcClient.Core.Automation;
using AcClient.Core.Automation.VTank.Meta;
using static AcClient.Core.Tests.Automation.VTank.Meta.Met;

namespace AcClient.Core.Tests.Automation.VTank.Meta;

public class MetaViewTests
{
    private const string Xml = """
        <?xml version="1.0"?>
        <view width="88" height="49" title="Buffs"><control progid="DecalControls.FixedLayout" type="layout">
          <control type="button" name="Pause" left="5" top="5" width="70" height="20" text="Pause" actionexpr="uisetlabel[uigetcontrol[W,Pause],Resume]" setstate="Paused" />
          <control type="static" name="Info" left="5" top="60" width="70" height="15" text="Hello" />
          <control type="slider" name="S" />
        </control></view>
        """;

    private static (MetaModule Meta, BotEngine Engine) Rig()
    {
        var meta = new MetaModule { Expressions = new MetaExpressionBridge() };
        var engine = new BotEngine(new FakeBotHost(), [meta]);
        engine.Tick(new DateTime(2026, 1, 1));
        meta.Load(Parse(File(("Default", 0, I(0), 0, I(0)), ("Paused", 0, I(0), 0, I(0)))));
        return (meta, engine);
    }

    [Fact]
    public void The_window_is_read_and_grows_to_fit_its_controls()
    {
        var skipped = new List<string>();
        var view = MetaView.Parse("W", Xml, skipped);
        Assert.Equal("Buffs", view.Title);
        Assert.Equal((88f, 75f), (view.Width, view.Height));
        Assert.Equal([MetaControlKind.Button, MetaControlKind.Label], view.Controls.Select(c => c.Kind));
        Assert.Equal("Paused", view.Find("pause")!.State);
        Assert.Equal(["slider"], skipped);
        Assert.Throws<FormatException>(() => MetaView.Parse("W", "<view"));
    }

    [Fact]
    public void A_button_runs_its_expression_and_goes_to_its_state()
    {
        var (meta, _) = Rig();
        var view = MetaView.Parse("W", Xml);
        meta.Views.Set(view);
        int changes = 0;
        meta.Views.Changed += () => changes++;
        meta.Press(view, view.Find("Pause")!);
        Assert.Equal("Paused", meta.CurrentState);
        Assert.Equal("Resume", view.Find("Pause")!.Text);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void The_ui_functions_see_the_windows()
    {
        var (meta, _) = Rig();
        var ex = meta.Expressions!;
        Assert.Equal(0.0, ex.Evaluate("uiviewexists[W]"));
        Assert.Equal(0.0, ex.Evaluate("uisetlabel[uigetcontrol[W,Pause],x]"));
        var view = MetaView.Parse("W", Xml);
        meta.Views.Set(view);
        Assert.Equal(1.0, ex.Evaluate("uiviewexists[W]"));
        Assert.Equal(1.0, ex.Evaluate("uisetvisible[uigetcontrol[W,Info],0]"));
        Assert.False(view.Find("Info")!.Visible);
        meta.Views.Show(view, false);
        Assert.Equal(0.0, ex.Evaluate("uiviewvisible[W]"));
        Assert.Equal(1.0, ex.Evaluate("uiviewexists[W]"));
    }

    [Fact]
    public void Unloading_the_meta_closes_its_windows()
    {
        var (meta, _) = Rig();
        meta.Views.Set(MetaView.Parse("W", Xml));
        meta.Unload();
        Assert.Equal(0, meta.Views.Count);
    }
}
