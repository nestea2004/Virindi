using AcClient.Core.Automation.MagTools.Items;
using AcClient.Core.Messages;
using AcClient.Core.Plugins.Rynth;
using AcClient.Core.Tests.Automation;
using AcClient.Core.World;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Tests.Plugins;

/// <summary>The calls that act in the game, as a plugin makes them.</summary>
[Collection("Rynth")]
public sealed unsafe class RynthActsTests : IDisposable
{
    private const uint Drudge = 0x80000010, Coins = 0x80000020, MoreCoins = 0x80000021, Pack = 0x80000030, Friend = 0x50000002;

    private readonly FakeBotHost _host = new();
    private readonly RynthPlugins _plugins;
    private readonly RynthPlugin _echo;
    private RynthApiTable _api;
    private bool _lifeTank;

    public RynthActsTests()
    {
        _host.Stance = CombatMode.NonCombat;
        _host.Add(new WorldObject(Drudge) { Name = "Drudge", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Attackable });
        _host.Add(new WorldObject(Friend) { Name = "Friend", Type = ItemType.Creature, DescriptionFlags = ObjectDescriptionFlags.Player | ObjectDescriptionFlags.Attackable });
        foreach (var (id, count) in new[] { (Coins, 60), (MoreCoins, 80) })
        {
            var o = new WorldObject(id) { Name = "Pyreal", Type = ItemType.Money };
            o.Details.StackSize = (ushort)count;
            o.Details.MaxStackSize = 100;
            _host.Carry(o);
        }
        _plugins = new RynthPlugins(new RynthGame(_host) { LifeTank = () => _lifeTank });
        _echo = _plugins.Load(typeof(EchoPlugin).Assembly.Location);
        fixed (RynthApiTable* t = &_api) ((delegate* unmanaged[Cdecl]<RynthApiTable*, void>)_echo.Export("EchoTable"))(t);
        _plugins.Tick();
        _host.Sent.Clear();
    }

    public void Dispose() => _plugins.Dispose();

    private static int Call(IntPtr f) => ((delegate* unmanaged[Cdecl]<int>)f)();
    private static int Call(IntPtr f, uint a) => ((delegate* unmanaged[Cdecl]<uint, int>)f)(a);
    private static int Call(IntPtr f, uint a, int b) => ((delegate* unmanaged[Cdecl]<uint, int, int>)f)(a, b);
    private static int Call(IntPtr f, uint a, uint b) => ((delegate* unmanaged[Cdecl]<uint, uint, int>)f)(a, b);
    private static int Call(IntPtr f, uint a, uint b, int c) => ((delegate* unmanaged[Cdecl]<uint, uint, int, int>)f)(a, b, c);
    private string Seen() => System.Runtime.InteropServices.Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)_echo.Export("EchoReport"))(0))!;

    [Fact]
    public void Fighting_reaches_the_game_and_players_are_never_prey()
    {
        Assert.Equal(1, Call(_api.ChangeCombatModeFn, 2));
        Assert.Equal(0, Call(_api.ChangeCombatModeFn, 3)); // no such stance
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<uint, int, float, int>)_api.MeleeAttackFn)(Drudge, 1, 0.5f));
        Assert.Equal(0, ((delegate* unmanaged[Cdecl]<uint, int, float, int>)_api.MeleeAttackFn)(0x99, 1, 0.5f));
        Assert.Equal(1, Call(_api.ObjectIsAttackableFn, Drudge));
        Assert.Equal(0, Call(_api.ObjectIsAttackableFn, Friend));
        // The attack key: at what was selected a moment ago, and only with a weapon up.
        Assert.Equal(0, ((delegate* unmanaged[Cdecl]<int, float, int>)_api.NativeAttackFn)(2, 1f));
        _host.Stance = CombatMode.Missile;
        Call(_api.SelectItemFn, Drudge);
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<int, float, int>)_api.NativeAttackFn)(2, 1f));
        Assert.Equal(["CombatMode Melee", "Attack 80000010 High 0.50", "Select 80000010", "Attack 80000010 Medium 1.00 missile"], _host.Sent);
    }

    [Fact]
    public void A_use_is_busy_until_the_server_answers()
    {
        Assert.Equal(0, Call(_api.GetBusyStateFn));
        Assert.Equal(1, Call(_api.CastSpellFn, Drudge, 27));
        Assert.Equal((1, 1), (Call(_api.GetBusyStateFn), Call(_api.GetCastBusyStateFn)));
        _plugins.Tick();
        _host.RaiseUseDone(0x1D);
        int count; uint error;
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<int*, uint*, int>)_api.GetLastUseDoneFn)(&count, &error));
        Assert.Equal((1, 0x1Du, 0), (count, error, Call(_api.GetBusyStateFn)));
        _plugins.Tick();
        Assert.Equal(["busy", "free"], Seen().Split('|').Where(s => s is "busy" or "free"));
        Assert.Equal(["Cast 27 on 80000010"], _host.Sent);
    }

    [Fact]
    public void Keys_held_steer_until_let_go()
    {
        Assert.Equal(1, Call(_api.SetMotionFn, 0x6500000D, 1)); // turn right
        Assert.Equal(1, Call(_api.SetMotionFn, 0x6500000F, 1)); // step right
        _plugins.Tick();
        Assert.Equal(((0, 1), 1), (_host.Held, _host.NavStrafeDirection));
        Call(_api.StopCompletelyFn);
        Assert.Equal(((0, 0), 0), (_host.Held, _host.NavStrafeDirection));

        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<float, int>)_api.TurnToHeadingFn)(90f));
        Call(_api.SetAutoRunFn, 1);
        _plugins.Tick();
        Assert.True(_host.FakeSteering.Running);
        Assert.Equal(MathF.PI / 2, _host.FakeSteering.Heading!.Value, 3);
        Call(_api.SetAutoRunFn, 0);
        Call(_api.StopCompletelyFn);
        Assert.False(_host.Steering.IsSteering);
    }

    [Fact]
    public void Nothing_drives_the_character_while_LifeTank_runs()
    {
        Call(_api.SetAutoRunFn, 1);
        _plugins.Tick();
        Assert.True(_host.Steering.IsSteering);
        int before, after;
        var state = (delegate* unmanaged[Cdecl]<int*, int>)_api.GetVTankStateFn;
        Assert.Equal(1, state(&before));
        _lifeTank = true;
        _plugins.Tick();
        Assert.False(_host.Steering.IsSteering); // not left running
        _host.Sent.Clear();
        _host.Steering.Steer(1.5f, true); // LifeTank's own
        _plugins.Tick();
        Assert.Equal(1.5f, _host.FakeSteering.Heading); // not taken from it
        Assert.Equal(3, state(&after));
        Assert.NotEqual(before, after);
        Assert.Equal(0, Call(_api.SetAutoRunFn, 1) + Call(_api.CastSpellFn, Drudge, 27) + Call(_api.ChangeCombatModeFn, 2)
            + ((delegate* unmanaged[Cdecl]<uint, int, float, int>)_api.MeleeAttackFn)(Drudge, 1, 1f));
        Assert.Equal(1, Call(_api.UseObjectFn, Coins)); // things can still be used and moved
        Assert.Equal(["Use 80000020"], _host.Sent);
    }

    [Fact]
    public void Stacks_merge_up_to_full_and_split()
    {
        Assert.Equal(1, Call(_api.MergeStackInternalFn, Coins, MoreCoins));
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<uint, uint, int, int, int>)_api.SplitStackInternalFn)(Coins, FakeBotHost.Me, 3, 25));
        Assert.Equal(1, Call(_api.GiveObjectToFn, Coins, Friend, 0)); // 0: all of it
        Assert.Equal(["Merge 80000020 onto 80000021 x20", "Split 25 of 80000020 to 50000001 slot 3", "Give 80000020 x60 to 50000002"], _host.Sent);
    }

    [Fact]
    public void An_armed_answer_is_given_once_and_only_to_a_good_chance()
    {
        var arm = (delegate* unmanaged[Cdecl]<uint, int, int, int>)_api.ArmConfirmationFn;
        Assert.Equal(-3, arm(5, 101, 1000));
        Assert.Equal(1, arm(5, 80, 5000));
        _host.RaiseQuestion(new ConfirmationRequest(5, 11, "You have a 45 percent chance of success. Go on?"));
        _host.RaiseQuestion(new ConfirmationRequest(5, 12, "You have a 95 percent chance of success. Go on?")); // the answer was spent
        int percent, outcome;
        var last = (delegate* unmanaged[Cdecl]<uint*, uint*, int*, int*, int*, int>)_api.GetLastConfirmationFn;
        Assert.Equal(2, last(null, null, &percent, &outcome, null));
        Assert.Equal((95, 1), (percent, outcome)); // left to the player
        arm(5, 80, 5000);
        _host.RaiseQuestion(new ConfirmationRequest(5, 13, "You have a 95 percent chance of success. Go on?"));
        Assert.Equal(["Confirm 11 no", "Confirm 13 yes"], _host.Sent);
    }

    [Fact]
    public void A_trade_is_told_and_steered()
    {
        Assert.Equal(0, Call(_api.TradeAcceptFn)); // none open
        Assert.Equal(1, Call(_api.TradeOpenFn, Friend));
        _host.RaiseTrade(new TradeEvent(TradeEventKind.Registered, Who: Friend));
        _host.RaiseTrade(new TradeEvent(TradeEventKind.ItemAdded, Item: Coins, Side: 1));
        _host.RaiseTrade(new TradeEvent(TradeEventKind.ItemAdded, Item: 0x90000001, Side: 2));
        _host.RaiseTrade(new TradeEvent(TradeEventKind.Accepted, Who: Friend));
        uint* s = stackalloc uint[20];
        s[0] = 72; s[18] = s[19] = 777;
        Assert.Equal(72, ((delegate* unmanaged[Cdecl]<uint*, int>)_api.GetTradeStateFn)(s));
        Assert.Equal((1u | 4 | 8 | 16, Friend, 1u, 1u, 777u), (s[1], s[4], s[6], s[7], s[18])); // nothing past the room given
        uint theirs;
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<int, uint*, int, int>)_api.GetTradeItemsFn)(2, &theirs, 1));
        Assert.Equal(0x90000001u, theirs);
        Assert.Equal(1, Call(_api.TradeAcceptFn));
        Assert.Equal(["Trade Open 50000002", "TradeAccept 50000002"], _host.Sent);
    }

    [Fact]
    public void A_shop_is_listed_and_bought_from()
    {
        var buy = (delegate* unmanaged[Cdecl]<uint, uint*, int, uint>)_api.VendorBuyFn;
        uint* want = stackalloc uint[2] { 0x90000005, 10 };
        Assert.Equal(0u, buy(0x80000077, want, 1)); // not open
        var ware = new WorldObject(0x90000005) { Name = "Lead Scarab" };
        ware.Details.Value = 5;
        var shop = new VendorInfo(0x80000077, ItemType.Gem, 0, 1000, true, 0.5f, 2f, 0, 0, "", [new VendorItem(-1, ware)]);
        _host.OpenVendor(shop);
        int* info = stackalloc int[64];
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<int*, int>)_api.GetVendorInfoFn)(info));
        Assert.Equal((0x80000077u, 1), ((uint)info[0], info[13]));
        uint order = buy(0x80000077, want, 1);
        Assert.NotEqual(0u, order);
        int* status = stackalloc int[40];
        ((delegate* unmanaged[Cdecl]<int*, int>)_api.GetVendorTradeStatusFn)(status);
        Assert.Equal((2, 100), (status[1], status[6])); // sent; ten at twice their value of 5
        _host.OpenVendor(shop); // the server lists the shop again after a purchase
        ((delegate* unmanaged[Cdecl]<int*, int>)_api.GetVendorTradeStatusFn)(status);
        Assert.Equal((3, 1), (status[1], status[2]));
    }

    [Fact]
    public void Refusals_are_kept_and_asked_for_messages_passed_on()
    {
        static GameMessage Event(uint type, params uint[] body) =>
            new(Opcode.GameEvent, new[] { FakeBotHost.Me, 1u, type }.Concat(body).SelectMany(BitConverter.GetBytes).ToArray());
        _plugins.ChatTyped("/listen");
        _host.ServerSends(Event(0x028A, 0x1D));
        _host.ServerSends(Event(0x00A0, Coins, 0x2B));
        _plugins.Tick();
        int count; uint error, type, item;
        Assert.Equal(1, ((delegate* unmanaged[Cdecl]<int*, uint*, uint*, uint*, int>)_api.GetLastWeenieErrorFn)(&count, &error, &type, &item));
        Assert.Equal((2, 0x2Bu, 0xA0u, Coins), (count, error, type, item));
        Assert.DoesNotContain("message", Seen());
        _host.ServerSends(Event(0x02EB, 7));
        _plugins.Tick();
        Assert.Contains("message F7B0 16", Seen());
    }
}
