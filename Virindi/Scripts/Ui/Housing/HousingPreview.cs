using System;
using System.Linq;
using AcClient.Core.Net;
using AcClient.Core.World.Housing;
using Godot;

namespace Virindi.Ui.Housing;

/// <summary>
/// "--housing-preview [sale|mine|none|list]": My House and a house sign with sample data, actions
/// printed instead of sent. "sale" (the default): a cottage for sale beside your villa;
/// "mine": your own villa's sign with upkeep owed; "none": no house; "list": the houses for sale. "--shot file.png" saves a frame and quits.
/// </summary>
public partial class HousingPreview : Control
{
    private readonly string _page;
    private const uint Me = 0x50000001;

    public HousingPreview(string page) => _page = page;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Screen.Backdrop(this);
        var ui = new HousingUi
        {
            Send = make => GD.Print($"would send action 0x{(uint)make(1).Payload.ToArray().Skip(8).Take(4).Select((b, i) => b << (8 * i)).Sum():X4}"),
            Me = () => Me,
            Carried = () => [(1, 273, 30_000, 0), (2, 273, 12_000, 0), (3, 7299, 2, 0)],
        };
        AddChild(ui);
        Callable.From(() => Fill(ui)).CallDeferred();

        var args = OS.GetCmdlineUserArgs();
        int shot = Array.IndexOf(args, "--shot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
    }

    private void Fill(HousingUi ui)
    {
        var s = ui.State;
        if (_page == "list")
        {
            // Made-up places spread round the towns.
            ui.Where = () => AcClient.Core.World.Map.Towns.All[3].Global;
            var cells = AcClient.Core.World.Map.Towns.All.SelectMany((t, i) => Enumerable.Range(0, 9).Select(k =>
            {
                float x = t.Global.X + MathF.Sin(i + k * 0.7f) * (200 + 150 * k), y = t.Global.Y + MathF.Cos(i + k * 0.7f) * (200 + 150 * k);
                return (uint)(x / 192) << 24 | (uint)(y / 192) << 16 | ((uint)(x % 192 / 24) * 8 + (uint)(y % 192 / 24) + 1);
            })).ToList();
            Apply(s, HouseState.StatusEvent, new PacketWriter().Write(2u));
            ui.Toggle();
            ui.House.ShowTab(1);
            var list = new PacketWriter().Write((uint)HouseType.Villa).Write(cells.Count);
            foreach (uint c in cells) list.Write(c);
            Apply(s, HouseState.AvailableEvent, list.Write(cells.Count + 12));
            return;
        }
        if (_page == "none") { Apply(s, HouseState.StatusEvent, new PacketWriter().Write(2u)); ui.Toggle(); return; }

        var data = new PacketWriter().Write(1797273779u).Write(1797878579u).Write((uint)HouseType.Villa).Write(0u);
        Payments(data, (1, 1, 273, "Pyreal", "Pyreals"));
        Payments(data, (10_000, 4_000, 273, "Pyreal", "Pyreals"), (2, 2, 7299, "Sturdy Iron Key", "Sturdy Iron Keys"));
        Apply(s, HouseState.DataEvent, data);
        var access = new PacketWriter().Write(0x10000002u).Write(2u).Write(0u).Write((ushort)3).Write((ushort)64)
            .Write(0x50000002u).Write(1u).WriteString16L("Ardent Lumen")
            .Write(0x50000003u).Write(0u).WriteString16L("Brisk Tallow")
            .Write(0x50000004u).Write(0u).WriteString16L("Cinder Moss")
            .Write(0);
        Apply(s, HouseState.AccessEvent, access);
        ui.Toggle();

        var sign = new PacketWriter().Write(0x7A000001u).Write(0x7B000002u);
        if (_page == "mine") sign.Write(Me).Write(0u);
        else sign.Write(0u).Write(1u);
        sign.Write(20).Write(-1).Write(0).Write(0).Write(0u).Write((uint)(_page == "mine" ? HouseType.Villa : HouseType.Cottage)).WriteString16L("");
        if (_page == "mine") Payments(sign, (1, 1, 273, "Pyreal", "Pyreals"));
        else Payments(sign, (40_000, 0, 273, "Pyreal", "Pyreals"), (2, 0, 7299, "Sturdy Iron Key", "Sturdy Iron Keys"));
        Payments(sign, (10_000, _page == "mine" ? 4_000 : 0, 273, "Pyreal", "Pyreals"), (2, _page == "mine" ? 2 : 0, 7299, "Sturdy Iron Key", "Sturdy Iron Keys"));
        Apply(s, HouseState.ProfileEvent, sign);
    }

    private static void Apply(HouseState s, uint type, PacketWriter w)
    {
        var r = new PacketReader(w.ToArray());
        s.Apply(type, ref r);
    }

    private static void Payments(PacketWriter w, params (int Count, int Paid, uint Wcid, string Name, string Plural)[] list)
    {
        w.Write(list.Length);
        foreach (var p in list) w.Write(p.Count).Write(p.Paid).Write(p.Wcid).WriteString16L(p.Name).WriteString16L(p.Plural);
    }
}
