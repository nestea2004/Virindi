using System.Globalization;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Movement;
using Godot;
using SysVector3 = System.Numerics.Vector3;

namespace Virindi.World;

/// <summary>
/// "--collision XXYY x,y --chase x,y": eight monsters of three sizes run at a player from there, as a server would send
/// them (where it has them itself, half a second apart and a little late). The
/// player stands, runs off for two seconds and stands again. Prints how deep a monster got into the player or
/// another, the furthest one went past, and the longest jump in a frame; --shot takes a picture at the end.
/// </summary>
public partial class ChaseCheck : Node3D
{
    private const float Speed = 8, PlayerSpeed = 7, Late = 0.15f, Every = 0.5f;
    private sealed class Monster { public ObjectMarker Marker = null!; public SysVector3 Server; public float Radius, Next; public Vector3 Last; public int Sent; }

    private readonly Main _main;
    private readonly Func<SysVector3, SysVector3> _ground;
    private readonly List<Monster> _pack = new();
    private readonly SysVector3 _from;
    private readonly Queue<(float At, SysVector3 Where)> _seen = new();
    private ObjectMarker _player = null!;
    private SysVector3 _at;
    private float _time, _inPlayer, _inOther, _jump, _nearest = 99, _floorOff;
    private readonly int _x, _y;
    private int _told;
    private float _lastDt;

    public ChaseCheck(Main main, int x, int y, SysVector3 player, SysVector3 from, Func<SysVector3, SysVector3> ground) =>
        (_main, _x, _y, _at, _from, _ground) = (main, x, y, player, from, ground);

    private Position At(SysVector3 local, float heading = 0)
    {
        uint room = _main.Cells is { } cells ? new AcClient.Core.Dat.Physics.CellLocator(cells.Library).Find(_x, _y, local) : 0;
        return new Position(room != 0 ? room : AcClient.Core.World.Movement.OutdoorCells.CellId(_x, _y, local.X, local.Y), local,
            AcClient.Core.World.Movement.OutdoorCells.RotationFor(heading));
    }

    private ObjectMarker Make(uint guid, float scale, SysVector3 at, bool self)
    {
        var obj = new WorldObject(guid) { Name = $"Body {guid & 0xFF}", SetupId = 0x02000001, Type = ItemType.Creature, Scale = scale, MotionTableId = 0x09000001, Position = At(at) };
        var marker = new ObjectMarker(obj, self, _main.Models!) { Silent = true };
        AddChild(marker);
        marker.SetMotion(MotionState.Idle);
        marker.Sync();
        return marker;
    }

    public override void _Ready()
    {
        _at = _ground(_at);
        _player = Make(0x50000001, 1, _at, self: true);
        for (int i = 0; i < 8; i++)
        {
            float scale = i % 3 == 0 ? 0.6f : i % 3 == 1 ? 1f : 1.8f;
            var at = _from + new SysVector3(i % 4 * 2.6f - 3.9f, i / 4 * 2.6f, 0);
            foreach (float up in (float[])[0, 3, -3, 6, -6]) // the ground there may be higher or lower
                if (_ground(at + SysVector3.UnitZ * up) is var found && found.Z != at.Z + up) { at = found; break; }
            _pack.Add(new Monster { Marker = Make(0x80000001 + (uint)i, scale, at, self: false), Server = at, Radius = 0.68f * scale, Next = 0.5f + i * 0.06f });
        }
    }

    public override void _Process(double delta)
    {
        float dt = _lastDt; // what the bodies moved by since the last look
        _lastDt = (float)delta;
        if (dt == 0) return;
        _time += dt;
        if (_time is > 5 and < 7)
        {
            var away = System.Numerics.Vector3.Normalize((_at - _from) with { Z = 0 });
            _at = _ground(_at + away * PlayerSpeed * dt);
            _player.SyncTo(At(_at));
        }
        _seen.Enqueue((_time, _at));
        while (_seen.Peek().At < _time - Late) _seen.Dequeue();
        var seen = _seen.Peek().Where;
        foreach (var m in _pack)
        {
            // The server's own: straight at where it knows the player to be, through the others.
            var to = (seen - m.Server) with { Z = 0 };
            float room = to.Length() - m.Radius - 0.68f - 0.6f;
            if (_time > 0.5f && room > 0) 
            {
                // A server's monsters stop at each other too.
                var step = to / to.Length() * Math.Min(room, Speed * dt);
                var others = _pack.Where(o => o != m).Select(o => new BodyObstacle(new(o.Server.X, o.Server.Y), o.Radius * 0.7f, o.Server.Z, o.Server.Z + 1.8f)).ToList();
                var moved = BodyObstacles.Clip(new(m.Server.X, m.Server.Y), new(step.X, step.Y), m.Radius * 0.7f, m.Server.Z, 1.8f, others);
                m.Server = _ground(m.Server + new SysVector3(moved.X, moved.Y, 0));
            }
            if (_time >= m.Next)
            {
                m.Next = _time + Every;
                if (m.Sent++ == 0 || (_time > 7.2f && m.Sent < 100))
                {
                    if (m.Sent > 1) m.Sent = 100;
                    m.Marker.SetMotion(MotionState.Idle with { ForwardCommand = MotionCommands.RunForward, ForwardSpeed = Speed / 4 / m.Marker.Object.Scale });
                    m.Marker.Chase(() => _player, new MotionTarget(_player.Object.Guid, 0, default, 0, 2, 0.6f,
                        MoveToFlags.CanRun | MoveToFlags.UseSpheres | MoveToFlags.Sticky, 15));
                }
                m.Marker.Object.Position = At(m.Server, MathF.Atan2(to.X, to.Y));
                m.Marker.Sync();
            }
            if (m.Marker.SolidGap(_player) is var gap) { _inPlayer = Math.Max(_inPlayer, -gap); _nearest = Math.Min(_nearest, gap); }
            foreach (var other in _pack) if (other != m) _inOther = Math.Max(_inOther, -m.Marker.SolidGap(other.Marker));
            if (m.Last != default && m.Marker.Position.DistanceTo(m.Last) / dt > 20 && _told++ < 12)
                GD.Print($"  {_time:0.00} s, frame {dt * 1000:0} ms: {m.Marker.Name} moved {m.Marker.Position - m.Last}");
            if (m.Last != default) _jump = Math.Max(_jump, m.Marker.Position.DistanceTo(m.Last) / dt);
            m.Last = m.Marker.Position;
            var here = (new SysVector3(m.Marker.Position.X, -m.Marker.Position.Z, m.Marker.Position.Y) + AcSpace.Origin) - new SysVector3(_x * 192f, _y * 192f, 0);
            if (Math.Abs(here.Z - _ground(here).Z) > 0.3f && _told++ < 12) GD.Print($"  {_time:0.00} s: {m.Marker.Name} at {here}, floor {_ground(here).Z:0.00}");
            _floorOff = Math.Max(_floorOff, Math.Abs(here.Z - _ground(here).Z));
        }
        if (GetViewport().GetCamera3D() is { } camera)
        {
            var feet = AcSpace.ToGodot(At(_at));
            camera.LookAtFromPosition(feet + new Vector3(5, 7, 5), feet, Vector3.Up);
        }
        if (_time < 11) return;
        GD.Print($"chase: into the player {_inPlayer:0.00} m, into each other {_inOther:0.00} m, nearest {_nearest:0.00} m; fastest {_jump:0.0} m/s; off the floor {_floorOff:0.00} m; stopped at {string.Join(" ", _pack.Select(m => m.Marker.SolidGap(_player).ToString("0.0", CultureInfo.InvariantCulture)))}");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--shot") is >= 0 and var shot) GetViewport().GetTexture().GetImage().SavePng(OS.GetCmdlineUserArgs()[shot + 1]);
        GetTree().Quit();
    }
}
