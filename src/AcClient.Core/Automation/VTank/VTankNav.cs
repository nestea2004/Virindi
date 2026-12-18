using System.Globalization;
using System.Numerics;
using System.Text;
using AcClient.Core.Automation.Nav;
using AcClient.Core.World;
using AcClient.Core.World.Map;

namespace AcClient.Core.Automation.VTank;

/// <summary>How a VirindiTank route is travelled (the number on a .nav file's second line).</summary>
public enum VTankNavType { Circular = 1, Linear = 2, Follow = 3, Once = 4 }

/// <summary>A VirindiTank waypoint's kind (the first line of each waypoint).</summary>
public enum VTankPointType
{
    Point = 0,
    /// <summary>An old-style portal waypoint: the portal's object id.</summary>
    PortalObsolete = 1,
    Recall = 2,
    Pause = 3,
    Chat = 4,
    OpenVendor = 5,
    /// <summary>Use a portal found by name and object class; its destination follows.</summary>
    Portal = 6,
    /// <summary>Talk to (use) an NPC found by name and object class.</summary>
    NpcTalk = 7,
    Checkpoint = 8,
    Jump = 9,
}

/// <summary>
/// One VirindiTank waypoint. Coordinates are AC map units as VTank writes them: east/west
/// (negative west), north/south (negative south) and height, all in units of 240 m.
/// </summary>
public sealed record VTankNavPoint(VTankPointType Type, double EastWest, double NorthSouth, double Z)
{
    /// <summary>Recall: the spell id (e.g. 2645 Portal Recall, 1635 Lifestone Recall).</summary>
    public uint SpellId { get; init; }
    /// <summary>Pause: milliseconds; Jump: milliseconds the jump is held.</summary>
    public double Milliseconds { get; init; }
    /// <summary>Chat: the text sent.</summary>
    public string Text { get; init; } = "";
    /// <summary>PortalObsolete / OpenVendor: the object id.</summary>
    public uint ObjectId { get; init; }
    /// <summary>Portal / NpcTalk / OpenVendor: the object's name.</summary>
    public string Name { get; init; } = "";
    /// <summary>Portal / NpcTalk: the object's class (Decal's ObjectClass: 14 portal, 37 NPC, ...).</summary>
    public int ObjectClass { get; init; }
    /// <summary>Portal / NpcTalk: where the object stands (map units), when VTank recorded it.</summary>
    public (double EastWest, double NorthSouth, double Z)? Target { get; init; }
    /// <summary>Jump: the heading to face, degrees clockwise from north.</summary>
    public double Heading { get; init; }
    /// <summary>Jump: whether shift (walk) is held, which makes a shorter jump.</summary>
    public bool Shift { get; init; }

    /// <summary>The waypoint as an AC position (outdoor cell numbering; navigation measures global metres, which also holds in dungeons).</summary>
    public Position Position => VTankNav.ToPosition(EastWest, NorthSouth, Z);
}

/// <summary>
/// A VirindiTank route (.nav file, "uTank2 NAV 1.2"): the header, the route type, then either
/// the followed character (Follow) or a count and the waypoints. Each waypoint is its type,
/// east/west, north/south, height and a 0, then what its type needs.
/// </summary>
public sealed class VTankNav
{
    public const string Header = "uTank2 NAV";

    public VTankNavType Type { get; init; }
    public List<VTankNavPoint> Points { get; } = new();
    /// <summary>Follow routes: who to follow.</summary>
    public string FollowName { get; init; } = "";
    public uint FollowId { get; init; }

    /// <summary>Reads a .nav file's text (a byte-order mark and CRLF or LF line ends are fine).</summary>
    public static VTankNav Parse(string text)
    {
        var r = new LineReader(text);
        if (!r.Next().StartsWith(Header, StringComparison.Ordinal)) throw r.Error("not a VirindiTank route (no \"uTank2 NAV\" header)");
        var type = (VTankNavType)r.Int();
        if (type == VTankNavType.Follow)
        {
            string name = r.Next();
            return new VTankNav { Type = type, FollowName = name, FollowId = (uint)r.Long() };
        }
        var nav = new VTankNav { Type = type };
        int count = r.Int();
        for (int i = 0; i < count; i++) nav.Points.Add(ReadPoint(r));
        return nav;
    }

    /// <summary>Reads a .nav file from bytes as VirindiTank wrote it.</summary>
    public static VTankNav Parse(byte[] bytes) => Parse(VTankText.Decode(bytes));

    private static VTankNavPoint ReadPoint(LineReader r)
    {
        var type = (VTankPointType)r.Int();
        double ew = r.Double(), ns = r.Double(), z = r.Double();
        r.Next(); // always 0
        var p = new VTankNavPoint(type, ew, ns, z);
        return type switch
        {
            VTankPointType.Point or VTankPointType.Checkpoint => p,
            VTankPointType.PortalObsolete => p with { ObjectId = (uint)r.Long() },
            VTankPointType.Recall => p with { SpellId = (uint)r.Long() },
            VTankPointType.Pause => p with { Milliseconds = r.Double() },
            VTankPointType.Chat => p with { Text = r.Next() },
            VTankPointType.OpenVendor => p with { ObjectId = (uint)r.Long(), Name = r.Next() },
            VTankPointType.Portal or VTankPointType.NpcTalk => p with
            {
                Name = r.Next(),
                ObjectClass = r.Int(),
                Target = r.Bool() ? (r.Double(), r.Double(), r.Double()) : null,
            },
            VTankPointType.Jump => p with { Heading = r.Double(), Shift = r.Bool(), Milliseconds = r.Double() },
            _ => throw r.Error($"unknown waypoint type {(int)type}"),
        };
    }

    /// <summary>
    /// The route as a LifeTank route. Circular becomes Loop, Linear (there and back) becomes
    /// Reverse, Once becomes Normal walked from its first waypoint. Every waypoint keeps what
    /// VirindiTank does there (a portal, recall, NPC, vendor, chat line, jump, pause or checkpoint).
    /// A follow route has no waypoints: see <see cref="FollowName"/>.
    /// </summary>
    public NavRoute ToNavRoute(string name, out NavType navType)
    {
        navType = Type switch { VTankNavType.Circular => NavType.Loop, VTankNavType.Linear => NavType.Reverse, _ => NavType.Normal };
        var route = new NavRoute { Name = name, StartAtFirst = Type == VTankNavType.Once };
        int n = 0;
        foreach (var p in Points) route.Waypoints.Add(ToWaypoint(p, n++));
        return route;
    }

    /// <summary>One VirindiTank waypoint as a LifeTank waypoint (<paramref name="index"/> names plain points "WP&lt;n&gt;").</summary>
    public static NavWaypoint ToWaypoint(VTankNavPoint p, int index)
    {
        var wp = NavWaypoint.At(p.Position, $"WP{index}");
        switch (p.Type)
        {
            case VTankPointType.Recall:
                wp.Kind = NavWaypointKind.Recall;
                wp.SpellId = p.SpellId;
                wp.Name = "Recall " + p.SpellId;
                break;
            case VTankPointType.Portal:
                wp.Kind = NavWaypointKind.Portal;
                wp.Target = p.Name;
                wp.ObjectClass = p.ObjectClass;
                wp.Name = "Portal: " + p.Name;
                break;
            case VTankPointType.PortalObsolete:
                wp.Kind = NavWaypointKind.PortalById;
                wp.ObjectId = p.ObjectId;
                wp.Name = $"Portal 0x{p.ObjectId:X8}";
                break;
            case VTankPointType.Pause:
                wp.Kind = NavWaypointKind.Pause;
                wp.Pause = p.Milliseconds / 1000.0;
                wp.Name = $"Pause {wp.Pause:0.#}s";
                break;
            case VTankPointType.Chat:
                wp.Kind = NavWaypointKind.Chat;
                wp.Text = p.Text;
                wp.Name = "Chat: " + p.Text;
                break;
            case VTankPointType.NpcTalk:
                wp.Kind = NavWaypointKind.NpcTalk;
                wp.Target = p.Name;
                wp.ObjectClass = p.ObjectClass;
                wp.Name = "Talk: " + p.Name;
                break;
            case VTankPointType.OpenVendor:
                wp.Kind = NavWaypointKind.OpenVendor;
                wp.Target = p.Name;
                wp.ObjectId = p.ObjectId;
                wp.Name = "Vendor: " + p.Name;
                break;
            case VTankPointType.Jump:
                wp.Kind = NavWaypointKind.Jump;
                wp.Heading = p.Heading;
                wp.Shift = p.Shift;
                wp.HoldMs = p.Milliseconds;
                wp.Name = $"Jump {p.Heading:0}°";
                break;
            case VTankPointType.Checkpoint:
                wp.Kind = NavWaypointKind.Checkpoint;
                wp.Name = "Checkpoint";
                break;
        }
        return wp;
    }

    /// <summary>Map units (east/west, north/south, height) as an AC position on the outdoor cell grid.</summary>
    public static Position ToPosition(double eastWest, double northSouth, double z)
    {
        var global = new MapCoordinates((float)northSouth, (float)eastWest).Global;
        int bx = Math.Clamp((int)MathF.Floor(global.X / 192f), 0, 0xFE), by = Math.Clamp((int)MathF.Floor(global.Y / 192f), 0, 0xFE);
        var local = new Vector3(global.X - bx * 192f, global.Y - by * 192f, (float)(z * MapCoordinates.MetresPerUnit));
        int cx = Math.Clamp((int)(local.X / 24), 0, 7), cy = Math.Clamp((int)(local.Y / 24), 0, 7);
        uint cell = ((uint)bx << 24) | ((uint)by << 16) | (uint)(cx * 8 + cy + 1);
        return new Position(cell, local, Quaternion.Identity);
    }

    /// <summary>Line-by-line reading with VTank's number formats (invariant culture) and the line number for errors.</summary>
    internal sealed class LineReader(string text)
    {
        private readonly string[] _lines = text.Replace("\r\n", "\n").Split('\n');
        private int _at;

        public int Line => _at;
        public bool AtEnd => _at >= _lines.Length || _lines.Skip(_at).All(l => l.Trim() == "");

        public string Next() => _at < _lines.Length ? _lines[_at++].TrimEnd('\r') : throw Error("the file ends early");
        public int Int() => int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : throw Error("expected a whole number");
        public long Long() => long.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : throw Error("expected a whole number");
        public double Double() => double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : throw Error("expected a number");
        public bool Bool() => Next().Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
        public FormatException Error(string what) => new($"Line {_at}: {what}.");
    }
}

/// <summary>Text as VirindiTank's files hold it: UTF-8, sometimes with a byte-order mark.</summary>
public static class VTankText
{
    public static string Decode(byte[] bytes) => new UTF8Encoding(false).GetString(bytes).TrimStart('﻿');
}
