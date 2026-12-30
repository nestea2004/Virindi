using Godot;

namespace Virindi.World;

/// <summary>
/// "--room-check XXYY [--views 40] [--save folder]": looks around a landblock from many places, in its rooms and
/// round its houses, and draws each view with the rooms out of sight hidden and again with all of them. The two
/// must look the same: a difference is something hidden that shows. Prints the draw calls and frame times too.
/// </summary>
public partial class RoomCheck(Main main, int x, int y) : Node3D
{
    public override void _Ready() => _ = Run();

    private async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? After(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        int views = int.TryParse(After("--views"), out int n) ? n : 40;
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }

        AcSpace.Origin = new System.Numerics.Vector3(x * 192f + 96f, y * 192f + 96f, 0);
        var terrain = new Terrain(main.Dats!, main.Models!, main.GroundTextures, main.Cells);
        AddChild(terrain);
        terrain.LoadAround(x, y);
        var camera = new Camera3D { Far = 2000, Near = 0.05f, Fov = 70 };
        AddChild(new SkyController(main, null) { FixedDayFraction = 0.55, FixedDayGroup = 0, ShadowDistance = 200f, Underground = () => terrain.IsDungeon(x, y) ? camera.GlobalPosition + Vector3.Down * 1.7f : null });
        AddChild(camera);
        while (terrain.PendingBlocks > 0 || terrain.GetNodeOrNull($"Landblock {x:X2}{y:X2}") is null) await Frames(1);
        await Frames(30);
        if (terrain.Culling is not { } culling) { GD.Print("no culling"); GetTree().Quit(1); return; }

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        Engine.TimeScale = 0; // the clouds stand still
        var rng = new Random(11);
        var rooms = main.Cells!.Library.GetCells(x, y).Select(c => c.Cell).ToList();
        var houses = main.Dats!.GetLandblockInfo(x, y)!.Buildings;
        int bad = 0;
        double hidden = 0, whole = 0, hiddenDraws = 0, wholeDraws = 0;
        var view = GetViewport();
        for (int i = 0; i < views; i++)
        {
            System.Numerics.Vector3 at;
            if (houses.Count > 0 && i % 3 != 0)
            {
                float turn = rng.NextSingle() * MathF.Tau, far = 8 + rng.NextSingle() * 60;
                at = houses[rng.Next(houses.Count)].Origin + new System.Numerics.Vector3(MathF.Cos(turn) * far, MathF.Sin(turn) * far, 0);
                at.Z = Math.Max(at.Z, terrain.HeightAt(x * 192f + at.X, y * 192f + at.Y) ?? at.Z) + 1.7f + rng.NextSingle() * 4;
            }
            else at = rooms[rng.Next(rooms.Count)].Frame.Origin + new System.Numerics.Vector3(0, 0, 1.7f);
            var eye = AcSpace.ToGodot(new System.Numerics.Vector3(x * 192f, y * 192f, 0) + at);
            float heading = rng.NextSingle() * MathF.Tau;
            camera.LookAtFromPosition(eye, eye + new Vector3(MathF.Sin(heading), rng.NextSingle() * 0.6f - 0.35f, -MathF.Cos(heading)), Vector3.Up);

            async Task<(Image, double, double)> Take(bool all)
            {
                culling.ShowAll = all;
                await Frames(6);
                ulong from = Time.GetTicksUsec();
                await Frames(30);
                double ms = (Time.GetTicksUsec() - from) / 30_000.0;
                return (view.GetTexture().GetImage(), ms, view.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame));
            }
            var (a, ms1, draws1) = await Take(false);
            var (b, ms2, draws2) = await Take(true);
            hidden += ms1; whole += ms2; hiddenDraws += draws1; wholeDraws += draws2;
            int off = Different(a, b);
            if (off <= 20) continue;
            var (c, _, _) = await Take(true); // what moves by itself: the sky, water
            int still = Different(b, c);
            if (off <= still * 2 + 20) continue;
            bad++;
            GD.Print($"view {i} at {at} heading {Mathf.RadToDeg(heading):0}: {off} pixels differ ({still} by themselves)");
            if (After("--save") is { } folder)
            {
                // Both, side by side, zoomed in on where they differ.
                var box = Where(a, b);
                var pair = Image.CreateEmpty(box.Size.X * 2, box.Size.Y, false, a.GetFormat());
                pair.BlitRect(a, box, Vector2I.Zero);
                pair.BlitRect(b, box, new Vector2I(box.Size.X, 0));
                int zoom = Math.Max(1, 1200 / pair.GetWidth());
                pair.Resize(pair.GetWidth() * zoom, pair.GetHeight() * zoom, Image.Interpolation.Nearest);
                pair.SavePng($"{folder}/{x:X2}{y:X2}-{i}.png");
            }
        }
        // As in play: the camera turning where it stands, a degree a frame.
        culling.ShowAll = false;
        await Frames(3);
        culling.ResetTiming();
        for (int i = 0; i < 360; i++) { camera.RotateY(Mathf.Pi / 180); await Frames(1); }
        GD.Print($"Room check {x:X2}{y:X2}: {bad} of {views} views differ; {hiddenDraws / views:0} draws and {hidden / views:0.00} ms a frame, against {wholeDraws / views:0} and {whole / views:0.00} with every room; {(double)culling.Spent / Math.Max(1, culling.Looks) / 1000:0.000} ms to work out each");
        GetTree().Quit(bad == 0 ? 0 : 1);
    }

    private static Rect2I Where(Image a, Image b)
    {
        Rect2I? box = null;
        for (int py = 0; py < a.GetHeight(); py++)
        for (int px = 0; px < a.GetWidth(); px++)
        {
            var (p, q) = (a.GetPixel(px, py), b.GetPixel(px, py));
            if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 36 / 255f)
                box = box?.Expand(new Vector2I(px, py)) ?? new Rect2I(px, py, 1, 1);
        }
        return (box ?? new Rect2I(0, 0, 1, 1)).Grow(30).Intersection(new Rect2I(Vector2I.Zero, a.GetSize()));
    }

    private static int Different(Image a, Image b)
    {
        var (p, q) = (a.GetData(), b.GetData());
        int size = p.Length / (a.GetWidth() * a.GetHeight()), count = 0;
        for (int i = 0; i + 2 < p.Length; i += size)
            if (Math.Abs(p[i] - q[i]) + Math.Abs(p[i + 1] - q[i + 1]) + Math.Abs(p[i + 2] - q[i + 2]) > 36) count++;
        return count;
    }
}
