using AcClient.Core.Automation.Options;

namespace AcClient.Core.Automation
{
    public partial interface IBotHost
    {
        /// <summary>A traveller that takes the character to a named place (RynthNav's Go); null when there is none.</summary>
        Nav.ITravel? Travel => null;
    }

    public sealed partial class GameClientBotHost
    {
        /// <summary>RynthNav's Go, when RynthNav is loaded (set by the UI).</summary>
        public Nav.ITravel? Travel { get; set; }
    }
}

namespace AcClient.Core.Automation.Nav
{
    /// <summary>How a trip stands: running, and the traveller's own line ("walk to …", "arrived at Holtburg").</summary>
    public readonly record struct TravelReport(bool Active, string Line)
    {
        /// <summary>The line of a trip that ended at its goal ("arrived …", or "went through" a dungeon's portal).</summary>
        public bool Arrived => Line.StartsWith("arrived", StringComparison.OrdinalIgnoreCase)
            || Line.StartsWith("went through", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Takes the character somewhere by name, with portals, recalls and walking (RynthNav's Go).</summary>
    public interface ITravel
    {
        /// <summary>The traveller is loaded and answering.</summary>
        bool Available { get; }
        /// <summary>Starts a trip to a place, a dungeon, a town or coordinates ("Holtburg", "42.1N, 33.6E").</summary>
        void Go(string place);
        void Stop();
        /// <summary>How the trip stands now; null when the traveller can't be asked.</summary>
        TravelReport? Report { get; }
    }

    /// <summary>The Travel page's settings: where to go, and the route to hunt on there.</summary>
    public sealed class TravelSettings
    {
        public string Place { get; set; } = "";
        /// <summary>The route to walk on arrival: a saved route's name, or a VirindiTank route's; "" keeps the current route.</summary>
        public string Route { get; set; } = "";
    }

    /// <summary>
    /// Travel, then hunt: RynthNav takes the character to a place (portals, recalls, walking),
    /// and on arrival LifeTank loads the chosen route and hunts. While the trip runs, fighting and
    /// the route wait (healing can still step in); a trip that ends anywhere but its goal stops the
    /// macro, so it doesn't hunt in the wrong place. "/lt travel &lt;place&gt; [then &lt;route&gt;]"
    /// does the same from chat or a meta.
    /// </summary>
    public sealed class TravelModule : BotModule<TravelSettings>, IMacroCommandHandler
    {
        /// <summary>A trip that hasn't started after this long has failed.</summary>
        public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(15);

        public enum Phase { None, Starting, Travelling }

        private Phase _phase;
        private DateTime _since;
        private string _goingTo = "", _then = "", _startLine = "";
        private BotContext? _ctx;

        public override MacroState State => MacroState.Travel;
        /// <summary>Over fighting, looting, buffing and the route; under healing and stamina.</summary>
        public override int Priority => 75;

        public Phase Trip => _phase;
        /// <summary>What the Travel page shows: the trip's own line, or how the last one ended.</summary>
        public string Line { get; private set; } = "";

        /// <summary>A saved route by name (the UI's route files); null when there's no such route.</summary>
        public Func<string, NavRoute?>? SavedRoute { get; set; }

        public override void Attach(BotContext ctx)
        {
            _ctx = ctx;
            // The macro stopped mid-trip: the trip stops too.
            ctx.Engine.StateChanged += () =>
            {
                if (_phase != Phase.None && !ctx.Engine.Running) Cancel(ctx, "the macro stopped");
            };
        }

        /// <summary>
        /// Starts a trip to <paramref name="place"/>, then a hunt on <paramref name="route"/> ("" keeps
        /// the current route), and starts the macro. Returns why it can't, or null.
        /// </summary>
        public string? Start(BotContext ctx, string place, string route)
        {
            place = place.Trim();
            route = route.Trim();
            if (place.Length == 0) return "Where to? Type a place, a dungeon, a town or coordinates.";
            if (ctx.Host.Travel is not { Available: true } travel) return "RynthNav isn't loaded, so there's no way to travel.";
            if (route.Length > 0 && !RouteExists(ctx, route)) return $"There's no route called \"{route}\" (saved or VirindiTank).";

            Settings.Place = place;
            Settings.Route = route;
            _goingTo = place;
            _then = route;
            _phase = Phase.Starting;
            _since = ctx.Now;
            Line = "starting the trip to " + place;
            _startLine = travel.Report?.Line ?? "";
            travel.Go(place);
            ctx.Log(this, $"Travelling to {place}" + (route.Length > 0 ? $", then hunting on {route}" : ", then hunting"), BotLogLevel.Action);
            ctx.Engine.Start();
            return null;
        }

        /// <summary>Stops the trip (and RynthNav's walk).</summary>
        public void Cancel(BotContext ctx, string why)
        {
            if (_phase == Phase.None) return;
            _phase = Phase.None;
            ctx.Host.Travel?.Stop();
            Line = "trip stopped: " + why;
            ctx.Log(this, "Trip stopped: " + why, BotLogLevel.Action);
        }

        public override bool WantsControl(BotContext ctx) => _phase != Phase.None;

        // The wait for the trip to start counts from when the macro first gets to it.
        public override void Begin(BotContext ctx) { if (_phase == Phase.Starting) _since = ctx.Now; }

        public override BotStatus Tick(BotContext ctx)
        {
            if (_phase == Phase.None) return BotStatus.Done;
            if (ctx.Host.Travel?.Report is not { } report)
            {
                Finish(ctx, arrived: false, "RynthNav stopped answering");
                return BotStatus.Failed;
            }
            if (report.Line.Length > 0) Line = report.Line;

            if (_phase == Phase.Starting)
            {
                if (report.Active) { _phase = Phase.Travelling; return BotStatus.Running; }
                // Already there: the trip began and ended between two looks.
                if (report.Arrived && report.Line != _startLine) { Finish(ctx, arrived: true, report.Line); return BotStatus.Done; }
                if (ctx.Now - _since < StartWait) return BotStatus.Running;
                Finish(ctx, arrived: false, "it didn't start" + (report.Line.Length > 0 ? $" ({report.Line})" : ""));
                return BotStatus.Failed;
            }

            if (report.Active) return BotStatus.Running;
            bool arrived = report.Arrived;
            Finish(ctx, arrived, report.Line.Length > 0 ? report.Line : "it ended");
            return arrived ? BotStatus.Done : BotStatus.Failed;
        }

        private void Finish(BotContext ctx, bool arrived, string line)
        {
            _phase = Phase.None;
            if (!arrived)
            {
                Line = $"trip to {_goingTo} ended: {line}";
                ctx.Log(this, $"The trip to {_goingTo} ended without getting there ({line}): stopping the macro", BotLogLevel.Warning);
                ctx.Engine.Stop();
                return;
            }
            Line = line + (_then.Length > 0 ? $"; hunting on {_then}" : "; hunting");
            ctx.Log(this, $"There ({line}): hunting" + (_then.Length > 0 ? $" on {_then}" : ""), BotLogLevel.Action);
            if (_then.Length == 0 || ctx.TryModule<NavModule>() is not { } nav) return;
            if (SavedRoute?.Invoke(_then) is { } saved)
            {
                nav.SetRoute(saved);
                nav.SetEnableNav(true);
                ctx.Log(this, $"Loaded route {saved.Name} ({saved.Count} waypoints)");
            }
            else
            {
                var (_, message) = nav.LoadVTankFile(_then, enable: true);
                ctx.Log(this, message);
            }
        }

        private bool RouteExists(BotContext ctx, string route) =>
            SavedRoute?.Invoke(route) is not null
            || (ctx.TryModule<NavModule>()?.VTankRouteNames().Any(n => n.Equals(route, StringComparison.OrdinalIgnoreCase)) ?? false);

        // ------------------------------------------------------------------ "/lt travel"

        public IEnumerable<string> CommandHelp =>
        [
            "travel <place> [then <route>] : RynthNav takes you there, then the macro hunts (on that route)",
            "travel stop : stops the trip;  travel : how the trip stands",
        ];

        public bool TryCommand(BotContext ctx, string verb, IReadOnlyList<string> args, Action<string> reply)
        {
            if (!verb.Equals("travel", StringComparison.OrdinalIgnoreCase)) return false;
            string all = string.Join(' ', args).Trim();
            if (all.Length == 0) { reply(_phase == Phase.None ? (Line.Length > 0 ? "Travel: " + Line : "No trip under way.") : $"Travelling to {_goingTo}: {Line}"); return true; }
            if (all.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                if (_phase == Phase.None) reply("No trip under way.");
                else { Cancel(ctx, "asked to"); reply("Trip stopped."); }
                return true;
            }
            var (place, route) = Split(all);
            reply(Start(ctx, place, route) ?? $"Travelling to {place}" + (route.Length > 0 ? $", then hunting on {route}." : ", then hunting."));
            return true;
        }

        /// <summary>"Holtburg then My Route" → ("Holtburg", "My Route"); no " then ": no route.</summary>
        public static (string Place, string Route) Split(string text)
        {
            int at = text.LastIndexOf(" then ", StringComparison.OrdinalIgnoreCase);
            return at < 0 ? (text.Trim(), "") : (text[..at].Trim(), text[(at + 6)..].Trim());
        }
    }
}
