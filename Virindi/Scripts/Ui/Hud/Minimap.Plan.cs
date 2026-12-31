using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Ui.Hud;

// The radar's indoor side: the floor plan, marks on other levels, names on hover, click to target.
public partial class Minimap
{
    private partial class Radar
    {
        private const float LevelGap = 3f; // metres up or down before something counts as on another level

        /// <summary>The floor plan of the landblock the player is in, while indoors.</summary>
        public FloorPlan? Plan;
        public bool InDungeon;
        public uint? Target;
        /// <summary>A mark was clicked: its guid.</summary>
        public event Action<uint>? Picked;

        private static readonly Color DungeonGround = new("#0B0A09"), SeaGround = new(0.06f, 0.12f, 0.22f);
        private PlanView _plan = null!;

        /// <summary>Puts the floor plan between the map and the marks, cut to the map's circle.</summary>
        private void AddPlan()
        {
            var clip = new Circle(this) { MouseFilter = MouseFilterEnum.Ignore, ClipChildren = ClipChildrenMode.Only, ShowBehindParent = true };
            clip.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(clip);
            _plan = new PlanView(this) { MouseFilter = MouseFilterEnum.Ignore };
            _plan.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            clip.AddChild(_plan);
        }

        /// <summary>The marks under a point on the radar, nearest first.</summary>
        private List<Blip> Under(Vector2 at)
        {
            if (!HasCentre) return [];
            float scale = MapRadius / RangeMetres;
            Vector2 Where(Blip b) => Size / 2f + ToScreen(b.East - Centre.X, b.North - Centre.Y, scale);
            return Blips.Where(b => Where(b).DistanceTo(Size / 2f) <= MapRadius - 3f && Where(b).DistanceTo(at) <= 7f)
                .OrderBy(b => Where(b).DistanceTo(at)).ToList();
        }

        private bool PickAt(Vector2 at)
        {
            if (Under(at) is not [var nearest, ..]) return false;
            Picked?.Invoke(nearest.Guid);
            return true;
        }

        /// <summary>What is under the pointer, a line each: "Drudge Prowler (Monster), 12 m, above you".</summary>
        public override string _GetTooltip(Vector2 at)
        {
            var under = Under(at);
            var lines = under.Take(6).Select(b =>
            {
                string kind = b.Bond switch
                {
                    BlipBond.FellowshipLeader => "Fellowship leader",
                    BlipBond.Fellow => "Fellow",
                    BlipBond.Allegiance => "Allegiance",
                    _ => RadarBlips.NameOf(b.Kind),
                };
                string name = b.Name.Length == 0 || b.Name == kind ? kind : $"{b.Name} ({kind})";
                float metres = new Vector2(b.East - Centre.X, b.North - Centre.Y).Length(), up = b.Up - Centre.Z;
                return $"{name}, {metres:0} m" + (up > LevelGap ? ", above you" : up < -LevelGap ? ", below you" : "");
            }).ToList();
            if (under.Count > 6) lines.Add($"and {under.Count - 6} more");
            return string.Join("\n", lines);
        }

        /// <summary>
        /// One mark, a shape to each kind: monsters round, players round and ringed, NPCs and
        /// vendors square, fellows a green triangle (the leader's pointing up), players of your
        /// allegiance a hollow square, portals hollow, lifestones a diamond, doors a bar, corpses a cross.
        /// Indoors, things on another level are faint, with an arrow up or down.
        /// </summary>
        private void DrawBlip(Vector2 at, Blip blip)
        {
            // Indoors the marks are a size up: rooms are small and the plan is busy behind them.
            float r = Plan is null ? blip.Radius : blip.Radius * 1.3f, up = blip.Up - Centre.Z;
            bool level = Plan is null || MathF.Abs(up) <= LevelGap;
            var colour = level ? blip.Colour : blip.Colour with { A = blip.Colour.A * 0.5f };
            var edge = new Color(0, 0, 0, level ? 0.85f : 0.5f);
            if (!level)
            {
                float way = up > 0 ? -1 : 1;
                var tip = at + new Vector2(r + 4, way * 3);
                DrawColoredPolygon([tip, tip + new Vector2(-2.6f, -way * 4.5f), tip + new Vector2(2.6f, -way * 4.5f)], colour);
            }
            if (blip.Guid == Target) DrawArc(at, r + 4f, 0, Mathf.Tau, 24, Colors.White, 1.5f, antialiased: true);
            if (blip.Bond is BlipBond.Fellow or BlipBond.FellowshipLeader)
            {
                float way = blip.Bond == BlipBond.FellowshipLeader ? -1 : 1, s = r + 1.5f;
                Vector2[] Triangle(float size) => [at + new Vector2(0, way * size), at + new Vector2(-size, -way * size * 0.75f), at + new Vector2(size, -way * size * 0.75f)];
                DrawColoredPolygon(Triangle(s + 2f), edge);
                DrawColoredPolygon(Triangle(s), colour);
                return;
            }
            if (blip.Bond == BlipBond.Allegiance)
            {
                DrawRect(new Rect2(at - new Vector2(r, r), new Vector2(2 * r, 2 * r)), edge, filled: false, width: 4f);
                DrawRect(new Rect2(at - new Vector2(r, r), new Vector2(2 * r, 2 * r)), colour, filled: false, width: 2f);
                return;
            }
            switch (blip.Kind)
            {
                case BlipKind.Portal:
                    DrawCircle(at, r + 1f, edge);
                    DrawCircle(at, r, colour);
                    DrawCircle(at, r * 0.45f, Colors.Black);
                    break;
                case BlipKind.LifeStone:
                    var diamond = new[] { at + new Vector2(0, -r - 1), at + new Vector2(r + 1, 0), at + new Vector2(0, r + 1), at + new Vector2(-r - 1, 0) };
                    DrawColoredPolygon(diamond, colour);
                    DrawPolyline([.. diamond, diamond[0]], edge, 1f, antialiased: true);
                    break;
                case BlipKind.Npc or BlipKind.Vendor:
                    DrawRect(new Rect2(at - new Vector2(r + 1, r + 1), new Vector2(2 * r + 2, 2 * r + 2)), edge);
                    DrawRect(new Rect2(at - new Vector2(r, r), new Vector2(2 * r, 2 * r)), colour);
                    break;
                case BlipKind.Door:
                    DrawRect(new Rect2(at - new Vector2(4, 2.5f), new Vector2(8, 5)), edge);
                    DrawRect(new Rect2(at - new Vector2(3, 1.5f), new Vector2(6, 3)), colour);
                    break;
                case BlipKind.Corpse:
                    foreach (var (c, w) in new[] { (edge, 3.4f), (colour, 1.6f) })
                    {
                        DrawLine(at + new Vector2(-3, -3), at + new Vector2(3, 3), c, w, antialiased: true);
                        DrawLine(at + new Vector2(-3, 3), at + new Vector2(3, -3), c, w, antialiased: true);
                    }
                    break;
                case BlipKind.Player or BlipKind.PlayerKiller or BlipKind.PlayerKillerLite or BlipKind.Admin:
                    DrawCircle(at, r + 2.2f, edge);
                    DrawArc(at, r + 1.4f, 0, Mathf.Tau, 20, colour, 1f, antialiased: true);
                    DrawCircle(at, r - 0.6f, colour);
                    break;
                default:
                    DrawCircle(at, r + 0.8f, edge);
                    DrawCircle(at, r, colour);
                    break;
            }
        }

        /// <summary>The circle the floor plan is cut to.</summary>
        private partial class Circle(Radar radar) : Control
        {
            public override void _Draw() => DrawCircle(Size / 2f, radar.MapRadius + 1f, Colors.White);
        }

        /// <summary>
        /// The floor plan, as meshes in metres (so turning and walking only moves them): the floors
        /// and walls of the player's level bright, levels near above and below dim, others not drawn.
        /// </summary>
        private partial class PlanView(Radar radar) : Control
        {
            // Dark floors under bright walls, so rooms read by their outlines; other levels only as faint walls.
            private static readonly Color Floor = new("#2F2A22"), Wall = new("#E6CB82"), OtherWall = new("#BFA772");
            private const float WallPixels = 2.1f, SameLevel = 1.5f, NearLevel = 9f, OtherShare = 0.3f;
            private FloorPlan? _built;
            private float _builtScale;
            private List<(PlanLevel Level, ArrayMesh Floor, ArrayMesh? Walls)> _meshes = new();

            public override void _Draw()
            {
                if (!radar.HasCentre || radar.Plan is not { } plan) return;
                float scale = radar.MapRadius / radar.RangeMetres;
                if (plan != _built || scale != _builtScale) Build(plan, scale);

                var place = new Transform2D(
                    new Vector2(scale, 0).Rotated(-radar.ViewRotation), new Vector2(0, -scale).Rotated(-radar.ViewRotation),
                    Size / 2f + radar.ToScreen(plan.BlockX * 192f - radar.Centre.X, plan.BlockY * 192f - radar.Centre.Y, scale));
                // Furthest level first; the player's own last, on top.
                float Off(PlanLevel level) => MathF.Abs(level.HeightOff(radar.Centre.Z));
                var near = _meshes.Where(m => Off(m.Level) <= NearLevel).ToList();
                foreach (var (level, _, walls) in near.Where(m => Off(m.Level) > SameLevel).OrderByDescending(m => Off(m.Level)))
                    if (walls is not null) DrawMesh(walls, null, place, OtherWall with { A = OtherShare });
                foreach (var (level, floor, walls) in near.Where(m => Off(m.Level) <= SameLevel))
                {
                    DrawMesh(floor, null, place, Floor);
                    if (walls is not null) DrawMesh(walls, null, place, Wall);
                }
            }

            private void Build(FloorPlan plan, float scale)
            {
                float half = WallPixels / 2f / scale;
                var floors = _meshes.ToDictionary(m => m.Level, m => m.Floor, ReferenceEqualityComparer.Instance);
                var meshes = new List<(PlanLevel, ArrayMesh, ArrayMesh?)>();
                foreach (var level in plan.Levels)
                {
                    var walls = new List<Vector2>(level.Walls.Count * 3);
                    for (int i = 0; i + 1 < level.Walls.Count; i += 2)
                    {
                        var a = new Vector2(level.Walls[i].X, level.Walls[i].Y);
                        var b = new Vector2(level.Walls[i + 1].X, level.Walls[i + 1].Y);
                        var along = (b - a).Normalized() * half;
                        var side = new Vector2(-along.Y, along.X);
                        (a, b) = (a - along, b + along); // square ends, so corners meet
                        walls.AddRange([a + side, b + side, b - side, a + side, b - side, a - side]);
                    }
                    meshes.Add((level,
                        floors.GetValueOrDefault(level) ?? Triangles(level.Floor.Select(p => new Vector2(p.X, p.Y)).ToArray()),
                        walls.Count == 0 ? null : Triangles(walls.ToArray())));
                }
                _meshes = meshes;
                _built = plan;
                _builtScale = scale;
            }

            private static ArrayMesh Triangles(Vector2[] points)
            {
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = points;
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                return mesh;
            }
        }
    }
}
