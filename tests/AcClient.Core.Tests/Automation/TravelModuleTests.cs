using AcClient.Core.Automation;
using AcClient.Core.Automation.Nav;
using Xunit;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    public ITravel? Travel { get; set; }
}

/// <summary>A pretend RynthNav: records what it was told and reports what the test sets.</summary>
internal sealed class FakeTravel : ITravel
{
    public bool Available { get; set; } = true;
    public List<string> Told { get; } = new();
    public TravelReport? Report { get; set; } = new TravelReport(false, "ready");
    public void Go(string place) => Told.Add("go " + place);
    public void Stop() { Told.Add("stop"); Report = new TravelReport(false, "stopped"); }
}

public class TravelModuleTests
{
    private static readonly DateTime T0 = new(2026, 1, 1);

    private sealed class Fighter : BotModule
    {
        public override int Priority => 40;
        public override MacroState State => MacroState.Combat;
        public int Ticks;
        public override bool WantsControl(BotContext ctx) => true;
        public override BotStatus Tick(BotContext ctx) { Ticks++; return BotStatus.Running; }
    }

    private static (BotEngine, TravelModule, NavModule, Fighter, FakeTravel) Make()
    {
        var travel = new FakeTravel();
        var host = new FakeBotHost { Travel = travel };
        var trip = new TravelModule();
        var nav = new NavModule();
        var fighter = new Fighter();
        var engine = new BotEngine(host, [trip, nav, fighter]);
        trip.SavedRoute = name => name == "Crypt loop" ? new NavRoute { Name = "Crypt loop" } : null;
        return (engine, trip, nav, fighter, travel);
    }

    [Fact]
    public void Travels_first_then_hunts_on_the_route()
    {
        var (engine, trip, nav, fighter, travel) = Make();
        Assert.Null(trip.Start(engine.Context, "Holtburg", "Crypt loop"));
        Assert.True(engine.Running);
        Assert.Equal(["go Holtburg"], travel.Told);

        engine.Tick(T0);
        Assert.Equal(MacroState.Travel, engine.State);
        travel.Report = new TravelReport(true, "walk to 42.1N, 33.6E");
        engine.Tick(T0.AddSeconds(1));
        engine.Tick(T0.AddSeconds(2));
        Assert.Equal(TravelModule.Phase.Travelling, trip.Trip);
        Assert.Equal(0, fighter.Ticks);                       // no fighting on the way

        travel.Report = new TravelReport(false, "arrived at Holtburg");
        engine.Tick(T0.AddSeconds(3));
        Assert.Equal(TravelModule.Phase.None, trip.Trip);
        Assert.Equal("Crypt loop", nav.Route.Name);
        Assert.True(nav.Settings.EnableNav);
        engine.Tick(T0.AddSeconds(4));
        Assert.Equal(MacroState.Combat, engine.State);       // and now the hunt
        Assert.True(engine.Running);
    }

    [Fact]
    public void A_trip_that_ends_short_stops_the_macro()
    {
        var (engine, trip, _, fighter, travel) = Make();
        trip.Start(engine.Context, "Holtburg", "");
        travel.Report = new TravelReport(true, "walk");
        engine.Tick(T0);
        travel.Report = new TravelReport(false, "no way there");
        engine.Tick(T0.AddSeconds(1));
        Assert.False(engine.Running);
        Assert.Contains("no way there", trip.Line);
        Assert.Equal(0, fighter.Ticks);
    }

    [Fact]
    public void A_trip_that_never_starts_fails_and_stopping_the_macro_stops_the_trip()
    {
        var (engine, trip, _, _, travel) = Make();
        trip.Start(engine.Context, "Nowhere", "");
        engine.Tick(T0);
        engine.Tick(T0 + TravelModule.StartWait + TimeSpan.FromSeconds(1));
        Assert.False(engine.Running);
        Assert.Contains("didn't start", trip.Line);

        trip.Start(engine.Context, "Holtburg", "");
        travel.Report = new TravelReport(true, "walk");
        engine.Tick(T0.AddMinutes(1));
        engine.Stop();
        Assert.Equal(TravelModule.Phase.None, trip.Trip);
        Assert.Equal("stop", travel.Told[^1]);
    }

    [Fact]
    public void Says_why_it_cannot_start()
    {
        var (engine, trip, _, _, travel) = Make();
        Assert.NotNull(trip.Start(engine.Context, "", ""));
        Assert.NotNull(trip.Start(engine.Context, "Holtburg", "No such route"));
        travel.Available = false;
        Assert.Contains("RynthNav", trip.Start(engine.Context, "Holtburg", ""));
        Assert.False(engine.Running);
        Assert.Empty(travel.Told);
    }

    [Theory]
    [InlineData("Holtburg then Crypt loop", "Holtburg", "Crypt loop")]
    [InlineData("42.1N, 33.6E", "42.1N, 33.6E", "")]
    [InlineData("Tou-Tou THEN loop", "Tou-Tou", "loop")]
    public void Splits_the_place_from_the_route(string text, string place, string route) =>
        Assert.Equal((place, route), TravelModule.Split(text));

    [Fact]
    public void The_chat_command_starts_and_stops_a_trip()
    {
        var (engine, trip, _, _, travel) = Make();
        var said = new List<string>();
        Assert.True(trip.TryCommand(engine.Context, "travel", ["Holtburg", "then", "Crypt", "loop"], said.Add));
        Assert.Equal("go Holtburg", travel.Told[0]);
        Assert.Equal("Crypt loop", trip.Settings.Route);
        Assert.True(trip.TryCommand(engine.Context, "travel", ["stop"], said.Add));
        Assert.Equal("Trip stopped.", said[^1]);
        Assert.False(trip.TryCommand(engine.Context, "nav", [], said.Add));
    }
}
