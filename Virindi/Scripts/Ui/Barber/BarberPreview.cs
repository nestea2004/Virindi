using System;
using System.Linq;
using AcClient.Core.Dat.CharGen;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using Godot;

namespace Virindi.Ui.Barber;

/// <summary>
/// "--barber-preview [--heritage 1] [--gender 1]": the barber with a made-up character in starting
/// clothes, the reply printed instead of sent. "--body": the whole figure; "--random N": N random
/// looks; "--plain": without crown, flames or floating; "--accept" and "--yes": accepted, and answered.
/// "--shot file.png" saves a frame and quits.
/// </summary>
public partial class BarberPreview(Main main) : Control
{
    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Screen.Backdrop(this);
        var args = OS.GetCmdlineUserArgs();
        int Number(string flag, int otherwise) =>
            Array.IndexOf(args, flag) is var i and >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int n) ? n : otherwise;

        var portal = main.Dats!.Portal;
        var data = CharGenData.Load(portal)!;
        var heritage = data.Heritages.First(h => h.Id == Number("--heritage", 1));
        var sex = heritage.Genders.First(g => g.Id == Number("--gender", 1));
        var dressed = CharGenLook.Build(sex, new CharGenAppearance { HairStyle = 3, SkinHue = 0.4, HairHue = 0.3, ShirtColor = sex.ClothingColors.FirstOrDefault(), PantsColor = sex.ClothingColors.LastOrDefault() },
            id => PaletteSet.Load(portal, id), id => ClothingTable.Load(portal, id));
        var me = new WorldObject(0x50000001) { Name = "Sample", SetupId = dressed.Setup, MotionTableId = sex.MotionTable, Appearance = dressed.Look, Scale = 1f };
        var ui = new BarberUi(main.Models, Effects.EffectResources.For(main.Dats, main.Models!))
        {
            Portal = portal,
            Me = () => me,
            Kind = () => ((int)heritage.Id, (int)sex.Id),
            Say = text => GD.Print("chat: " + text),
            Send = make => GD.Print("would send " + Convert.ToHexString(make(1).Payload.ToArray())),
        };
        AddChild(ui);

        // How this character sits down: what the draft makes of the look it was dressed in.
        var start = new BarberDraft(heritage.Id, sex, new BarberLook(), id => PaletteSet.Load(portal, id));
        start.Set(BarberFeature.HairStyle, 3);
        start.Set(BarberFeature.Skin, 2);
        start.Set(BarberFeature.HairShade, 4);
        start.SetSpecial(true);
        Callable.From(() =>
        {
            ui.Start(start.Build());
            if (args.Contains("--body")) Press(ui.Window, "Body");
            for (int i = Number("--random", 0); i > 0; i--) Press(ui.Window, "Random");
            if (args.Contains("--plain")) foreach (var c in ui.Window.FindChildren("*", nameof(CheckBox), true, false).Cast<CheckBox>()) c.ButtonPressed = false;
            if (args.Contains("--accept")) Press(ui.Window, "Accept");
            if (args.Contains("--yes")) ui.LookArrived();
        }).CallDeferred();

        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
            GetTree().CreateTimer(Math.Max(1.5, Number("--after", 0))).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(args[shot + 1]); GetTree().Quit(); };
    }

    private static void Press(Node window, string text)
    {
        foreach (var b in window.FindChildren("*", nameof(Button), true, false).Cast<Button>())
            if (b.Text == text && !b.Disabled) b.EmitSignal(BaseButton.SignalName.Pressed);
    }
}
