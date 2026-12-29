using System.Text.Json.Serialization;

namespace AcClient.Core.Automation.Nav;

/// <summary>
/// The Nav tab's settings (LifeTank's chkEnableNav / chkEnableSticky / chkEnableFollow, the route
/// name and nav type, plus clsNav's constants made adjustable). Kept in the profile under "Nav";
/// <see cref="StickNavModule"/> and <see cref="FollowNavModule"/> read them from <see cref="NavModule"/>.
/// </summary>
public sealed class NavSettings
{
    public bool FollowAroundCorners { get; set; }
    public double NavFarStopRange { get; set; }
    public float UsePortalDistance { get; set; }
    // ---- route (chkEnableNav, ID_ROUTE_NAME, ID_ROUTE_NAVTYPE)
    /// <summary>Walk the route when nothing more important is going on.</summary>
    public bool EnableNav { get; set; }
    /// <summary>Let the route take priority over combat and looting, below healing and buffs.</summary>
    public bool NavPriorityBoost { get; set; }
    public NavType NavType { get; set; } = NavType.Loop;
    /// <summary>The route being walked, kept in the profile too so it is there at the next login.</summary>
    public NavRoute Route { get; set; } = new();
    /// <summary>Within this many metres a waypoint counts as reached (WP_HIT_RADIUS, 1 in LifeTank).</summary>
    public float WaypointHitRadius { get; set; } = 2f;
    /// <summary>
    /// Seconds to stand at each waypoint before going on, letting the rest of the macro look
    /// around (WAYPOINT_DELAY, 2 in LifeTank; 0 walks straight on).
    /// </summary>
    public double WaypointDelay { get; set; }
    /// <summary>While recording, a waypoint is added every this many metres walked.</summary>
    public float RecordDistance { get; set; } = 10f;
    /// <summary>
    /// Where VirindiTank's routes (.nav) are read from, for the Nav page's import and
    /// "/lt nav load". Only ever read: nothing is written there.
    /// </summary>
    public string VTankFolder { get; set; } = DefaultVTankFolder;
    public const string DefaultVTankFolder = @"C:\Turbine\Plugins-Dev\VirindiTank";

    /// <summary>
    /// Walk round walls when the straight way to a waypoint is blocked or the walk gets stuck:
    /// through the game's rooms indoors, on RynthNav's navmesh (its NavData tiles) outdoors.
    /// Off, it walks straight, as LifeTank did.
    /// </summary>
    public bool UseNavMesh { get; set; } = true;
    /// <summary>Use closed, unlocked doors directly ahead while walking a route.</summary>
    public bool OpenDoors { get; set; }
    /// <summary>Maximum distance to the door in metres.</summary>
    public double DoorOpenRange { get; set; } = 2.0;
    /// <summary>Identify closed doors this near (metres) while walking, to know the locked ones beforehand; 0: don't.</summary>
    public double DoorIDRange { get; set; }
    /// <summary>
    /// Pick locked doors in the way when the Lockpick skill is at least the door's difficulty plus this.
    /// Null: locked doors are left alone and no lockpick is used.
    /// </summary>
    public int? DoorLockpickMargin { get; set; }

    // ---- stuck detection (not in LifeTank, which only retimed its run key)
    /// <summary>No progress (less than <see cref="StuckDistance"/> moved) for this long counts as stuck.</summary>
    public double StuckSeconds { get; set; } = 3;
    public float StuckDistance { get; set; } = 1f;
    /// <summary>Recoveries tried (jump, sidestep left and right, turn aside) before giving the waypoint up.</summary>
    public int MaxStuckRetries { get; set; } = 5;

    // ---- sticky (chkEnableSticky; LifeTank didn't keep the anchor between sessions, nor this)
    [JsonIgnore] public bool EnableSticky { get; set; }
    /// <summary>Within this many metres of the anchor counts as on it.</summary>
    public float StickyRadius { get; set; } = 1.5f;
    /// <summary>Go back to the anchor once farther than this.</summary>
    public float StickyReturnDistance { get; set; } = 3f;
    /// <summary>Farther than this from the anchor turns sticky off (MAX_STICKY_RANGE).</summary>
    public float MaxStickyRange { get; set; } = 20f;
    /// <summary>Seconds allowed to run back before giving up for a while (MAX_STICKY_RUN).</summary>
    public double MaxStickyRun { get; set; } = 5;
    /// <summary>Seconds to wait after failing to reach the anchor (RUN_PAUSE).</summary>
    public double RunPause { get; set; } = 15;

    // ---- follow (chkEnableFollow, chkNoCombatFollow)
    [JsonIgnore] public bool EnableFollow { get; set; }
    /// <summary>The player (or creature) to follow, by name.</summary>
    public string FollowName { get; set; } = "";
    /// <summary>Keep following even when there are monsters to fight (chkNoCombatFollow).</summary>
    public bool NoCombatFollow { get; set; }
    /// <summary>Start moving once the followed one is this far (FOLLOW_RANGE).</summary>
    public float FollowRange { get; set; } = 5f;
    /// <summary>Stop this close (FOLLOW_STICK_DISTANCE).</summary>
    public float FollowStickDistance { get; set; } = 3f;
    /// <summary>Farther than this the followed one is lost (FOLLOW_DISTANCE_LOST).</summary>
    public float FollowDistanceLost { get; set; } = 90f;
}
