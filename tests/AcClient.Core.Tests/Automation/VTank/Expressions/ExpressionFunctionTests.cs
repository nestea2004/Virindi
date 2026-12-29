using AcClient.Core.World.Inventory;
using System.Numerics;
using AcClient.Core.Automation.VTank.Expressions;
using AcClient.Core.Messages;
using AcClient.Core.Tests.Automation.Buffs;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Character;
using AcClient.Core.World.Combat;
using AcClient.Core.World.Interaction;
using AcClient.Core.World.Quests;
using AcClient.Core.World.Social;

namespace AcClient.Core.Tests.Automation.VTank.Expressions;

/// <summary>The library functions: the general ones, and the game ones against the fake game.</summary>
public class ExpressionFunctionTests
{
    private readonly FakeBotHost _host = new();
    private readonly MetaExpressionEngine _engine;
    private readonly List<string> _log = new();
    private readonly FakeControl _control = new();
    private DateTime _now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    public ExpressionFunctionTests()
    {
        _engine = new MetaExpressionEngine(new BotHostMetaWorld(_host), log: _log.Add) { Control = _control, Clock = () => _now };
        _host.SpellTable = BuffsTestKit.Spells();
    }

    private object Eval(string e)
    {
        Assert.True(_engine.TryEvaluate(e, out var v, out var error), error);
        return v;
    }

    private double Num(string e) => Assert.IsType<double>(Eval(e));
    private string Text(string e) => Assert.IsType<string>(Eval(e));

    private static Position At(float x, float y, float z = 0, uint cell = 0xA9B40011) => new(cell, new Vector3(x, y, z), Quaternion.Identity);

    private WorldObject Monster(uint guid, string name, float x, float y, uint wcid = 0) => _host.Add(new WorldObject(guid)
    {
        Name = name, Type = ItemType.Creature, WeenieClassId = wcid, Position = At(x, y),
        DescriptionFlags = ObjectDescriptionFlags.Attackable,
    });

    // ---------------------------------------------------------------- general functions

    [Fact]
    public void Maths()
    {
        Assert.Equal(3.0, Num("abs[-3]"));
        Assert.Equal(2.0, Num("floor[2.7]"));
        Assert.Equal(3.0, Num("ceiling[2.1]"));
        Assert.Equal(3.0, Num("round[2.5]"));
        Assert.Equal(2.35, Num("round[2.345,2]"));
        Assert.Equal(4.0, Num("sqrt[16]"));
        Assert.Equal(Math.PI / 4, Num("atan2[1,1]"), 9);
        Assert.Equal(0.0, Num("sin[0]"));
        for (int i = 0; i < 20; i++) Assert.InRange(Num("randint[1,4]"), 1, 3);
        Assert.Equal(5.0, Num("randint[5,5]"));
        Assert.Equal(1.0, Num("floor[stopwatchelapsedseconds[stopwatchcreate[]]/60]+1"));
        Assert.Equal(1.0, Num("125%60/5"));
    }

    [Fact]
    public void Text_functions()
    {
        Assert.Equal(5.0, Num("strlen[hello]"));
        Assert.Equal("12", Text("cstr[12]"));
        Assert.Equal(12.5, Num("cnumber[`12.5`]"));
        Assert.Equal(0.0, Num("cnumber[abc]"));
        Assert.Equal("3.14", Text("cstrf[3.14159,`0.00`]"));
        Assert.Equal("FF", Text("hexstr[255]"));
        Assert.Equal(65.0, Num("ord[A]"));
        Assert.Equal("A", Text("chr[65]"));
        Assert.Equal("123", Text("getregexmatch[abc123def,`\\d+`]"));
        Assert.Equal("", Text("getregexmatch[abc,`\\d+`]"));
        Assert.Equal(3.0, Num("getobjectinternaltype[abc]"));
        Assert.Equal(1.0, Num("getobjectinternaltype[1]"));
        Assert.Equal(8.0, Num("getobjectinternaltype[listcreate[]]"));
    }

    [Fact]
    public void Logic_functions()
    {
        Assert.Equal("yes", Text("iif[1,yes,no]"));
        Assert.Equal("no", Text("iif[0,yes,no]"));
        Assert.Equal(1.0, Num("ifthen[1,`setvar[a,1]`,`setvar[b,1]`]"));
        Assert.Equal(0.0, Num("testvar[b]"));
        Assert.Equal(0.0, Num("ifthen[0,`setvar[c,1]`]"));
        Assert.Equal(0.0, Num("testvar[c]"));
        Assert.Equal(7.0, Num("exec[`3+4`]"));
    }

    [Fact]
    public void Delayed_expressions_run_when_due()
    {
        Assert.Equal(1.0, Num("setvar[step,1];delayexec[200,`setvar[step,2]`]"));
        _engine.Tick();
        Assert.Equal(1.0, Num("getvar[step]"));
        _now = _now.AddMilliseconds(250);
        _engine.Tick();
        Assert.Equal(2.0, Num("getvar[step]"));
        Assert.Equal(0, _engine.DelayedCount);
        Assert.False(_engine.TryEvaluate("delayexec[10,`cstr[`]", out _, out _));
    }

    [Fact]
    public void Lists()
    {
        Assert.Equal(3.0, Num("listcount[listcreate[a,b,c]]"));
        Assert.Equal(5.0, Num("listcount[listfromrange[1,5]]"));
        Assert.Equal(15.0, Num("listreduce[listfromrange[1,5],`$1+$2`]"));
        Assert.Equal("[3,2,1]", Text("cstr[listfromrange[3,1]]"));
        Assert.Equal("[a,b,c,d]", Text("$l=listcreate[a,b];listadd[$l,c];listadd[$l,d];cstr[$l]"));
        Assert.Equal("[a,x,b,c,d]", Text("cstr[listinsert[$l,x,1]]"));
        Assert.Equal("[a,b,c,d]", Text("cstr[listremove[$l,x]]"));
        Assert.Equal("[a,c,d]", Text("cstr[listremoveat[$l,1]]"));
        Assert.Equal("d", Text("listgetitem[$l,-1]"));
        Assert.Equal(1.0, Num("listcontains[$l,C]"));
        Assert.Equal(2.0, Num("listindexof[$l,d]"));
        Assert.Equal(-1.0, Num("listindexof[$l,zz]"));
        Assert.Equal(3.0, Num("listlastindexof[listcreate[1,2,1,2],2]"));
        Assert.Equal("[d,c,a]", Text("cstr[listreverse[$l]]"));
        Assert.Equal("d", Text("listpop[$l]"));
        Assert.Equal("a", Text("listpop[$l,0]"));
        Assert.Equal("[c]", Text("cstr[$l]"));
        Assert.Equal(0.0, Num("listcount[listclear[$l]]"));
        Assert.Equal("[1,2]", Text("$m=listcreate[1,2];$n=listcopy[$m];listadd[$n,3];cstr[$m]"));
    }

    [Fact]
    public void List_lambdas_see_index_item_and_accumulator()
    {
        Assert.Equal("[3,4]", Text("cstr[listfilter[listfromrange[1,4],`$1>2`]]"));
        Assert.Equal("[0,1,2]", Text("cstr[listmap[listcreate[a,b,c],`$0`]]"));
        Assert.Equal("[A!,B!]", Text("cstr[listmap[listcreate[A,B],`$1+\\!`]]"));
        Assert.Equal("abc", Text("listreduce[listcreate[a,b,c],`$2+$1`]"));
        Assert.Equal("[1,2,3]", Text("cstr[listsort[listcreate[3,1,2]]]"));
        Assert.Equal("[3,2,1]", Text("cstr[listsort[listcreate[1,3,2],`iif[$1<$2,1,iif[$1>$2,-1,0]]`]]"));
        Assert.Equal("[apple,Banana,cherry]", Text("cstr[listsort[listcreate[cherry,apple,Banana]]]"));
        Assert.Equal(0.0, Num("listreduce[listcreate[],`$1+$2`]"));
        // Outside a lambda $1 is an ordinary (unset) variable again.
        Assert.Equal(0.0, Num("listfilter[listcreate[1],`$1`];$1"));
    }

    [Fact]
    public void Dictionaries()
    {
        Assert.Equal(2.0, Num("$d=dictcreate[a,1,b,2];dictgetitem[$d,B]"));
        Assert.Equal(0.0, Num("dictgetitem[$d,zz]"));
        Assert.Equal(1.0, Num("dictadditem[$d,c,3]"));
        Assert.Equal(0.0, Num("dictadditem[$d,c,4]"));
        Assert.Equal(4.0, Num("$d{c}"));
        Assert.Equal(1.0, Num("dicthaskey[$d,a]"));
        Assert.Equal(1.0, Num("dictremovekey[$d,a]"));
        Assert.Equal(0.0, Num("dictremovekey[$d,a]"));
        Assert.Equal("[b,c]", Text("cstr[dictkeys[$d]]"));
        Assert.Equal("[2,4]", Text("cstr[dictvalues[$d]]"));
        Assert.Equal(2.0, Num("dictsize[$d]"));
        Assert.Equal(2.0, Num("dictsize[dictcopy[$d]]"));
        Assert.Equal(0.0, Num("dictsize[dictclear[$d]]"));
        Assert.False(_engine.TryEvaluate("dictcreate[a]", out _, out var error));
        Assert.Contains("pairs", error);
    }

    [Fact]
    public void Stopwatches()
    {
        Assert.Equal(11.0, Num("getobjectinternaltype[stopwatchcreate[]]"));
        Assert.Equal(0.0, Num("$w=stopwatchcreate[];stopwatchelapsedseconds[$w]"));
        Eval("stopwatchstart[$w]");
        Thread.Sleep(20);
        Assert.True(Num("stopwatchelapsedseconds[$w]") > 0);
        Eval("stopwatchstop[$w]");
        double stopped = Num("stopwatchelapsedseconds[$w]");
        Thread.Sleep(20);
        Assert.Equal(stopped, Num("stopwatchelapsedseconds[$w]"));
    }

    [Fact]
    public void Real_time()
    {
        Assert.Equal(new DateTimeOffset(_now).ToUnixTimeSeconds(), Num("getunixtime[]"));
        Assert.Equal("2026-12-17", Text("getdatetimeutc[`yyyy-MM-dd`]"));
    }

    // ---------------------------------------------------------------- the character

    [Fact]
    public void Character_vitals_skills_and_attributes()
    {
        _host.Sheet.Name = "Aerin";
        _host.Sheet.Endurance = 100;
        _host.Sheet.Self = 100;
        _host.Sheet.VitalCurrent[0] = 30;
        _host.Sheet.VitalCurrent[2] = 75;
        var stats = _host.ExprCharacter;
        stats.SetAttribute(AttributeId.Strength, 90, 10, 0);
        stats.AttributeBonuses[AttributeId.Strength] = 20;
        stats.SetSkill(41, 50, SkillTraining.Specialized, 0, 10, 0, 0);
        stats.SkillBonuses[41] = 15;
        _host.SocialLevel = 126;

        Assert.Equal("Aerin", Text("getcharstringprop[1]"));
        Assert.Equal(126.0, Num("getcharintprop[25]"));
        Assert.Equal(30.0, Num("getcharvital_current[1]"));
        Assert.Equal(50.0, Num("getcharvital_buffedmax[1]"));
        Assert.Equal(75.0, Num("getcharvital_current[3]"));
        Assert.Equal(100.0, Num("getcharattribute_base[1]"));
        Assert.Equal(120.0, Num("getcharattribute_buffed[1]"));
        Assert.Equal(3.0, Num("getcharskill_traininglevel[41]"));
        Assert.Equal(1.0, Num("getcharskill_traininglevel[41]>=3||getcharskill_traininglevel[44]>=3"));
        Assert.Equal(0.0, Num("getcharskill_traininglevel[44]"));
        Assert.Equal(60.0, Num("getcharskill_base[41]"));
        Assert.Equal(75.0, Num("getcharskill_buffed[41]"));
        Assert.Equal(0.0, Num("getcharintprop[333]"));
        Assert.Equal(1.0, Num("getcharintprop[333]<5"));
    }

    [Fact]
    public void Burden_vitae_and_appraised_properties()
    {
        _host.ExprCharacter.SetAttribute(AttributeId.Strength, 100, 0, 0);
        _host.Add(new WorldObject(0x7001) { Name = "Anvil", ContainerId = FakeBotHost.Me }).Details.Burden = 7500;
        Assert.Equal(50.0, Num("getcharburden[]"));
        Assert.Equal(7500.0, Num("getcharintprop[5]"));
        _host.ExprCharacter.SetPropertyInt(Burden.AugmentationProperty, 5); // five Mights of the Seventh Mule: 300 a point
        Assert.Equal(25.0, Num("getcharburden[]"));

        _host.Enchantments.Update(new Enchantment(Enchantment.VitaeSpell, 1, 0, 0, 0, -1, 0, 0, 0, 0.9f, 0));
        Assert.Equal(10.0, Num("vitae[]"));

        var self = new ItemAppraisal { Guid = FakeBotHost.Me };
        self.Int64s[6] = 1_500_000;
        self.Bools[22] = true;
        self.Floats[30] = 2.5;
        _host.Appraisals[FakeBotHost.Me] = self;
        Assert.Equal(1.0, Num("getcharquadprop[6]==1500000"));
        Assert.Equal(1.0, Num("getcharboolprop[22]"));
        Assert.Equal(2.5, Num("getchardoubleprop[30]"));
    }

    [Fact]
    public void Combat_state()
    {
        _host.Stance = CombatMode.NonCombat;
        Assert.Equal(1.0, Num("getcombatstate[]==peace"));
        Assert.Equal(1.0, Num("setcombatstate[magic]"));
        Assert.Contains("CombatMode Magic", _host.Sent);
        Num("setcombatstate[2]");
        Assert.Contains("CombatMode Melee", _host.Sent);
        _host.Stance = CombatMode.Missile;
        Assert.Equal("Missile", Text("getcombatstate[]"));
        Assert.Equal(0.0, Num("getbusystate[]"));
        Assert.False(_engine.TryEvaluate("setcombatstate[dance]", out _, out _));
    }

    [Fact]
    public void Spells_known_cast_and_expiring()
    {
        _host.Spellbook.Learn(BuffsTestKit.Str6);
        Assert.Equal(1.0, Num($"getisspellknown[{BuffsTestKit.Str6}]"));
        Assert.Equal(0.0, Num($"getisspellknown[{BuffsTestKit.Str7}]"));
        Assert.Equal(1.0, Num($"isfalse[getisspellknown[{BuffsTestKit.Str7}]]"));
        Assert.Equal("Strength Self VI", Text($"spellname[{BuffsTestKit.Str6}]"));
        Assert.Equal(1.0, Num("listcount[getknownspells[]]"));

        _host.Enchantments.Update(new Enchantment((ushort)BuffsTestKit.Str6, 1, 1, 250, 0, 1800, FakeBotHost.Me, Enchantment.BeneficialFlag, 0, 1, 0));
        Assert.InRange(Num($"getspellexpiration[{BuffsTestKit.Str6}]"), 1790, 1800);
        Assert.InRange(Num("getspellexpirationbyname[strength self vi]"), 1790, 1800);
        Assert.Equal(0.0, Num($"getspellexpiration[{BuffsTestKit.Armor6}]"));

        _host.Stance = CombatMode.NonCombat;
        var wand = _host.Add(new WorldObject(0x7100) { Name = "Wand", Type = ItemType.Caster, ContainerId = FakeBotHost.Me });
        Assert.Equal(2.0, Num($"actiontrycastbyid[{BuffsTestKit.Str7}]"));      // not known
        Assert.Equal(0.0, Num($"actiontrycastbyid[{BuffsTestKit.Str6}]"));      // into magic first
        Assert.Contains("Wield 7100 Held", _host.Sent);
        Assert.Contains("CombatMode Magic", _host.Sent);
        _host.Stance = CombatMode.Magic;
        Monster(0x8001, "Drudge", 12, 10);
        Assert.Equal(1.0, Num($"actiontrycastbyidontarget[{BuffsTestKit.Str6},wobjectfindnearestmonster[]]"));
        Assert.Contains($"Cast {BuffsTestKit.Str6} on 8001", _host.Sent);
        wand.WielderId = FakeBotHost.Me;
        wand.ContainerId = 0;
        Assert.Equal(1.0, Num("actiontryequipanywand[]"));
    }

    // ---------------------------------------------------------------- places

    [Fact]
    public void Coordinates_and_distances()
    {
        _host.Player!.Position = At(96, 96, 24, 0x7F7F0001);
        var c = Assert.IsType<MetaCoordinates>(Eval("getplayercoordinates[]"));
        Assert.InRange(c.NorthSouth, -0.6, 0.6);
        Assert.Equal(0.1, c.Z, 6);
        Assert.Equal((double)0x7F7F0001, Num("getplayerlandcell[]"));
        Assert.Equal((double)0x7F7F0000, Num("getplayerlandblock[]"));
        Assert.Equal(12.3, Num("coordinategetns[coordinateparse[`12.3N, 45.6W`]]"), 4);
        Assert.Equal(-45.6, Num("coordinategetwe[coordinateparse[`12.3N, 45.6W`]]"), 4);
        Assert.Equal("12.3N, 45.6W", Text("coordinatetostring[coordinateparse[`12.3N, 45.6W`]]"));
        Assert.Equal(240.0, Num("coordinatedistanceflat[coordinateparse[`1N, 1E`],coordinateparse[`2N, 1E`]]"), 6);
        Assert.Equal(240.0 * Math.Sqrt(2), Num("coordinatedistancewithz[coordinateparse[`1N, 1E, 1`],coordinateparse[`2N, 1E, 0`]]"), 6);
        Assert.Equal(0.0, Num("coordinateparse[`nowhere`]"));
        Assert.Equal(0.0, Num("isportaling[]"));
        _host.NavTeleporting = true;
        Assert.Equal(1.0, Num("isportaling[]"));
    }

    [Fact]
    public void Headings()
    {
        _host.Player!.Position = At(10, 10);
        Monster(0x8001, "North", 10, 20);
        Monster(0x8002, "East", 20, 10);
        Assert.Equal(0.0, Num("getheadingto[wobjectfindnearestbynameandobjectclass[5,North]]"), 3);
        Assert.Equal(90.0, Num("getheadingto[wobjectfindnearestbynameandobjectclass[5,East]]"), 3);
        Assert.Equal(0.0, Num("getheading[wobjectgetplayer[]]"), 3);
    }

    // ---------------------------------------------------------------- world objects

    [Fact]
    public void Finding_objects_nearest_first()
    {
        Monster(0x8001, "Drudge Ravener", 30, 10, wcid: 100);
        Monster(0x8002, "Drudge Slinker", 15, 10, wcid: 101);
        _host.Add(new WorldObject(0x8003) { Name = "Gateway", Type = ItemType.Portal, Position = At(11, 10) });
        _host.Add(new WorldObject(0x8004) { Name = "Door", Position = At(12, 10), DescriptionFlags = ObjectDescriptionFlags.Door });
        _host.Add(new WorldObject(0x8005) { Name = "Shin Ro", Type = ItemType.Creature, Position = At(13, 10) });

        Assert.Equal((double)0x8002, Num("wobjectgetid[wobjectfindnearestmonster[]]"));
        Assert.Equal("Drudge Ravener", Text("wobjectgetname[wobjectfindnearestbytemplatetype[100]]"));
        Assert.Equal("Gateway", Text("wobjectgetname[wobjectfindnearestbynameandobjectclass[14,Gateway]]"));
        Assert.Equal("Shin Ro", Text("wobjectgetname[wobjectfindnearestbynameandobjectclass[37,Shin Ro]]"));
        Assert.Equal((double)0x8004, Num("wobjectgetid[wobjectfindnearestdoor[]]"));
        Assert.Equal(26.0, Num("wobjectgetobjectclass[wobjectfindnearestdoor[]]"));
        Assert.Equal(0.0, Num("wobjectfindnearestbytemplatetype[999]"));
        Assert.Equal(1.0, Num("getobjectinternaltype[wobjectfindnearestbytemplatetype[999]]"));
        Assert.Equal(7.0, Num("getobjectinternaltype[wobjectfindnearestmonster[]]"));
        Assert.Equal("[Drudge Slinker,Drudge Ravener]", Text("cstr[listmap[wobjectfindallbyobjectclass[5],`wobjectgetname[$1]`]]"));
        Assert.Equal(2.0, Num("listcount[wobjectfindallbynamerx[`^drudge`]]"));
        Assert.Equal((double)0x8001, Num("wobjectgetid[wobjectfindbyid[" + 0x8001 + "]]"));
        Assert.Equal(1.0, Num("wobjectisvalid[wobjectfindbyid[" + 0x8001 + "]]"));
        Assert.Equal(0.0, Num("wobjectisvalid[0]"));
        Assert.Equal((double)FakeBotHost.Me, Num("wobjectgetid[wobjectgetplayer[]]"));
        Assert.Equal(24.0, Num("wobjectgetobjectclass[wobjectgetplayer[]]"));
    }

    [Fact]
    public void Object_properties_and_health()
    {
        var mob = Monster(0x8001, "Drudge", 12, 10, wcid: 5054);
        mob.Details.Value = 9035;
        Assert.Equal(9035.0, Num("wobjectgetintprop[wobjectfindnearestbytemplatetype[5054],19]"));
        Assert.Equal(5054.0, Num("wobjectgettemplatetype[wobjectfindnearestmonster[]]"));
        Assert.Equal(-1.0, Num("wobjectgethealth[wobjectfindnearestmonster[]]"));
        _host.RaiseHealth(0x8001, 0.25f);
        Assert.Equal(0.25, Num("wobjectgethealth[wobjectfindnearestmonster[]]"));

        Assert.Equal(0.0, Num("wobjecthasdata[wobjectfindnearestmonster[]]"));
        Num("wobjectrequestdata[wobjectfindnearestmonster[]]");
        Assert.Contains("Appraise 8001", _host.Sent);
        var a = new ItemAppraisal { Guid = 0x8001 };
        a.Strings[16] = "A drudge.";
        a.Ints[2] = 3;
        a.Spells.Add(1234);
        a.Spells.Add(ItemAppraisal.ActiveEnchantment | 99);
        _host.Appraisals[0x8001] = a;
        Assert.Equal(1.0, Num("wobjecthasdata[wobjectfindnearestmonster[]]"));
        Assert.Equal("A drudge.", Text("wobjectgetstringprop[wobjectfindnearestmonster[],16]"));
        Assert.Equal(3.0, Num("wobjectgetintprop[wobjectfindnearestmonster[],2]"));
        Assert.Equal(-5.0, Num("wobjectgetintprop[wobjectfindnearestmonster[],777,-5]"));
        Assert.Equal("[1234,99]", Text("cstr[wobjectgetspellids[wobjectfindnearestmonster[]]]"));
        Assert.Equal("[99]", Text("cstr[wobjectgetactivespellids[wobjectfindnearestmonster[]]]"));

        var door = _host.Add(new WorldObject(0x8002) { Name = "Door", Position = At(11, 10), DescriptionFlags = ObjectDescriptionFlags.Door });
        Assert.Equal(0.0, Num("wobjectgetisdooropen[wobjectfindnearestdoor[]]"));
        door.PhysicsState = PhysicsState.Ethereal;
        Assert.Equal(1.0, Num("wobjectgetisdooropen[wobjectfindnearestdoor[]]"));
    }

    [Fact]
    public void Inventory_lookups_and_counts()
    {
        _host.Add(new WorldObject(0x7001) { Name = "Bottle of Water", WeenieClassId = 50, ContainerId = FakeBotHost.Me }).Details.StackSize = 3;
        _host.Add(new WorldObject(0x7002) { Name = "Bottle of Water", WeenieClassId = 50, ContainerId = FakeBotHost.Me }).Details.StackSize = 2;
        var pack = _host.Add(new WorldObject(0x7010) { Name = "Pack", Type = ItemType.Container, ContainerId = FakeBotHost.Me });
        pack.Details.ItemsCapacity = 24;
        _host.Add(new WorldObject(0x7003) { Name = "Al Arqas Town Stamp", ContainerId = 0x7010 });

        Assert.Equal((double)0x7001, Num("wobjectgetid[wobjectfindininventorybyname[bottle of water]]"));
        Assert.Equal(7.0, Num("getobjectinternaltype[wobjectfindininventorybyname[Al Arqas Town Stamp]]"));
        Assert.Equal(1.0, Num("getobjectinternaltype[wobjectfindininventorybyname[Mid-Stakes Gambling Token]]"));
        Assert.Equal(1.0, Num("wobjectfindininventorybynamerx[Town Stamp]!=0"));
        Assert.Equal((double)0x7001, Num("wobjectgetid[wobjectfindininventorybytemplatetype[50]]"));
        Assert.Equal(5.0, Num("getitemcountininventorybyname[Bottle of Water]"));
        Assert.Equal(5.0, Num("getitemcountininventorybynamerx[`^bottle`]"));
        Assert.Equal(5.0, Num("getinventorycountbytemplatetype[50]"));
        Assert.Equal(2.0, Num("listcount[wobjectfindallininventorybyname[Bottle of Water]]"));
        Assert.Equal(23.0, Num("getfreeitemslots[wobjectfindininventorybyname[Pack]]"));
        Assert.Equal(50.0, Num("getfreeitemslots[]"));
        Assert.Equal(1.0, Num("getcontaineritemcount[wobjectfindininventorybyname[Pack]]"));
    }

    [Fact]
    public void Open_container_contents_like_real_metas_loot()
    {
        var corpse = _host.Add(new WorldObject(0x9000) { Name = "Corpse of Drudge", Type = ItemType.Container, Position = At(11, 10), DescriptionFlags = ObjectDescriptionFlags.Corpse });
        _host.AddToContainer(corpse.Guid, new WorldObject(0x9001) { Name = "Pyreal" });
        _host.AddToContainer(corpse.Guid, new WorldObject(0x9002) { Name = "Bottle of Water" });
        Assert.Equal(0.0, Num("wobjectgetopencontainer[]"));
        Assert.Equal(0.0, Num("listcount[wobjectfindallbycontainer[wobjectgetopencontainer[]]]"));
        _host.ExprOpenContainer = corpse.Guid;
        Assert.Equal(27.0, Num("wobjectgetobjectclass[wobjectgetopencontainer[]]"));

        const string Rule = "setvar[Loot,listfilter[wobjectfindallbycontainer[wobjectgetopencontainer[]], `wobjectgetname[$1]#Bottle of Water`]] && listcount[$Loot] > 0 && (actiontryuseitem[$Loot{0}] || 1) && (vtsetmetastate[WaterforJiRaPing] || 1)";
        Assert.True(_engine.EvaluateCondition(Rule));
        Assert.Contains("Move 9002 to 50000001", _host.Sent); // picked up: "use" does nothing in a corpse
        Assert.Equal("WaterforJiRaPing", _control.MetaState);
    }

    [Fact]
    public void Actions_select_use_apply_give_and_salvage()
    {
        Monster(0x8001, "Drudge", 12, 10);
        var npc = _host.Add(new WorldObject(0x8005) { Name = "Shin Ro", Type = ItemType.Creature, Position = At(13, 10) });
        _host.Add(new WorldObject(0x7001) { Name = "Bottle of Water", ContainerId = FakeBotHost.Me }).Details.StackSize = 4;
        _host.Add(new WorldObject(0x7002) { Name = "Lucky Gold Letter", ContainerId = FakeBotHost.Me });

        Assert.Equal(1.0, Num("actiontryselect[wobjectfindnearestmonster[]]"));
        Assert.Equal((double)0x8001, Num("wobjectgetid[wobjectgetselection[]]"));
        Num("actiontryuseitem[wobjectfindnearestmonster[]]");
        Num("actiontryapplyitem[wobjectfindininventorybyname[Bottle of Water],wobjectfindininventorybyname[Lucky Gold Letter]]");
        Num("actiontrygiveitem[wobjectfindininventorybyname[Bottle of Water],wobjectfindnearestbynameandobjectclass[37,Shin Ro]]");
        Assert.Contains("Use 8001", _host.Sent);
        Assert.Contains("UseWith 7001 7002", _host.Sent);
        Assert.Contains("Give 7001 x4 to 8005", _host.Sent);
        Assert.Equal(37, MetaObjectClass.Of(npc));

        var ust = _host.Add(new WorldObject(0x7050) { Name = "Ust", Type = ItemType.TinkeringTool, ContainerId = FakeBotHost.Me });
        Num("ustadd[wobjectfindininventorybyname[Lucky Gold Letter]]");
        Assert.Equal(1.0, Num("ustopen[]"));
        Assert.Equal(1.0, Num("ustsalvage[]"));
        Assert.Contains($"Use {ust.Guid:X}", _host.Sent);
        Assert.Contains("Salvage 7050 7002", _host.Sent);
        Assert.Equal(0.0, Num("ustsalvage[]"));
    }

    [Fact]
    public void Motion_steers_forward()
    {
        Assert.Equal(1.0, Num("setmotion[Forward,1]"));
        Assert.True(_host.FakeSteering.Running);
        Assert.Equal(1.0, Num("getmotion[Forward]"));
        Num("setmotion[Forward,0]");
        Assert.False(_host.FakeSteering.IsSteering);
        Num("setmotion[Forward,1];clearmotion[]");
        Assert.False(_host.FakeSteering.IsSteering);
        Assert.Equal(0.0, Num("setmotion[TurnLeft,1]"));
        Assert.Single(_log);
    }

    // ---------------------------------------------------------------- chat, fellowship, quests, calendar, control

    [Fact]
    public void Chat_echo_and_status_hud()
    {
        _host.Sheet.Name = "Aerin";
        Num(@"chatbox[\/vt nav load +`hunt`]");
        Assert.Contains("Command /vt nav load hunt", _host.Sent);
        Num("chatbox[hello there]");
        Assert.Contains("Say hello there", _host.Sent);
        _host.TakeCommands = false;
        Num(@"chatbox[\/t Bob\, hi]");
        Assert.Contains("Tell Bob: hi", _host.Sent);
        Num(@"chatbox[\/f +getcharstringprop[1]+\ is here]");
        Assert.Contains("Fellow Aerin is here", _host.Sent);
        Num(@"echo[Bellas timer not up\!,15]");
        Assert.Contains("Bellas timer not up!", _host.Notices);
        Num("statushud[Kills,12];statushudcolored[Deaths,0,13]");
        Assert.Equal("12", _engine.StatusHud["kills"].Text);
        Assert.Equal(13, _engine.StatusHud["Deaths"].Color);
        Num("statushud[Kills,``]");
        Assert.False(_engine.StatusHud.ContainsKey("Kills"));
    }

    [Fact]
    public void Fellowship_functions()
    {
        Assert.Equal(0.0, Num("getfellowshipstatus[]"));
        Assert.Equal(0.0, Num("getfellowshipcount[]"));
        _host.SocialFellowship = new Fellowship("Hunters", FakeBotHost.Me, true, true, true, false,
        [
            new Fellow(FakeBotHost.Me, "Tester", 100, new Vital(10, 100), new Vital(100, 100), new Vital(100, 100), true),
            new Fellow(0x50000002, "Ally", 100, new Vital(25, 100), new Vital(100, 100), new Vital(100, 100), true),
        ]);
        Assert.Equal(1.0, Num("getfellowshipstatus[]"));
        Assert.Equal("Hunters", Text("getfellowshipname[]"));
        Assert.Equal(2.0, Num("getfellowshipcount[]"));
        Assert.Equal((double)FakeBotHost.Me, Num("getfellowshipleaderid[]"));
        Assert.Equal("Ally", Text("getfellowname[1]"));
        Assert.Equal((double)0x50000002, Num("getfellowid[1]"));
        Assert.Equal(1.0, Num("getfellowshipisleader[]"));
        Assert.Equal(1.0, Num("getfellowshipisopen[]"));
        Assert.Equal(0.0, Num("getfellowshiplocked[]"));
        Assert.Equal(0.0, Num("getfellowshipisfull[]"));
        Assert.Equal(1.0, Num("getfellowshipcanrecruit[]"));
        Assert.Equal(1.0, Num("listcontains[getfellownames[],Ally]"));
        Assert.Equal(2.0, Num("listcount[getfellowids[]]"));
    }

    [Fact]
    public void Quest_status_from_the_quest_log()
    {
        var log = new QuestLog();
        var now = new DateTimeOffset(_now);
        long recent = now.AddMinutes(-5).ToUnixTimeSeconds(), old = now.AddDays(-3).ToUnixTimeSeconds();
        log.Offer(new ChatLine(ChatMessageType.System, "", $"aerbaxcompletedwait - 1 solves ({recent})\"wait\" -1 86400"), now);
        log.Offer(new ChatLine(ChatMessageType.System, "", $"stipendtimer_monthly - 4 solves ({old})\"stipend\" -1 3600"), now);
        log.Offer(new ChatLine(ChatMessageType.System, "", $"darkisleflagged - 1 solves ({old})\"flag\" -1 0"), now);
        _host.ExprQuests = log;

        Assert.Equal(0.0, Num("getqueststatus[aerbaxcompletedwait]"));
        Assert.Equal(1.0, Num("getqueststatus[`stipendtimer_monthly`]==1"));
        Assert.Equal(1.0, Num("getqueststatus[broodmatronclawpickedup]"));
        _control.LegacyQuestStatus = true;
        Assert.Equal(1.0, Num("getqueststatus[aerbaxcompletedwait]!=0"));   // on its timer
        Assert.Equal(0.0, Num("getqueststatus[`stipendtimer_monthly`]"));   // timer ran out
        Assert.Equal(1.0, Num("getqueststatus[darkisleflagged]"));          // a flag the character has
        Assert.Equal(0.0, Num("getqueststatus[broodmatronclawpickedup]"));  // never done
        Assert.Equal(1.0, Num("testquestflag[darkisleflagged]"));
        Assert.Equal(0.0, Num("testquestflag[nothing]"));
        Assert.Equal(0.0, Num("isrefreshingquests[]"));
    }

    [Fact]
    public void Quest_status_as_utilitybelt_has_it()
    {
        var log = _host.ExprQuests = new QuestLog();
        var now = new DateTimeOffset(_now);
        long recent = now.AddMinutes(-5).ToUnixTimeSeconds();
        void Line(string s) => log.Offer(new ChatLine(ChatMessageType.System, "", s), now);
        Line($"waiting - 1 solves ({recent})\"wait\" -1 86400");
        Line($"ready - 1 solves ({recent})\"again\" -1 60");
        Line($"once - 1 solves ({recent})\"flag\" 1 0");
        Line($"tuskerkilltask - 25 solves ({recent})\"kills\" 25 0");
        void Check()
        {
            Assert.Equal(0.0, Num("getqueststatus[waiting]"));
            Assert.Equal(1.0, Num("getqueststatus[ready]"));
            Assert.Equal(0.0, Num("getqueststatus[once]"));
            Assert.Equal(1.0, Num("getqueststatus[tuskerkilltask]"));
            Assert.Equal(1.0, Num("getqueststatus[neverheardof]"));
        }
        Check();
        log.BeginRefresh(now); // asking for the list again changes none of it
        Check();
    }

    [Fact]
    public void Monthly_stipend_uses_live_counts_and_timer_boundaries()
    {
        var log = _host.ExprQuests = new QuestLog();
        var now = new DateTimeOffset(_now);
        const string monthly = "getquestktprogress[stipendscollectedinamonth]<4 || getqueststatus[`stipendtimer_monthly`]==1";
        Assert.Equal(0.0, Num("getqueststatus[missing]"));
        log.BeginRefresh(now);
        log.Tick(now.AddSeconds(15));
        Assert.Equal(0.0, Num("getqueststatus[missing]"));
        log.BeginRefresh(now);
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", $"StipendsCollectedInAMonth - 4 solves ({now.ToUnixTimeSeconds()})\"count\" 4 0"), now);
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", $"stipendtimer_monthly - 1 solves ({now.ToUnixTimeSeconds()})\"timer\" -1 3600"), now);
        Assert.Equal(1.0, Num("isrefreshingquests[]"));
        Assert.Equal(0.0, Num("getqueststatus[missing]"));
        log.Tick(now.AddSeconds(5));
        Assert.Equal(4.0, Num("getquestktprogress[stipendscollectedinamonth]"));
        Assert.Equal(4.0, Num("getquestktrequired[stipendscollectedinamonth]"));
        Assert.Equal(0.0, Num("getquestktrequired[missing]"));
        Assert.Equal(0.0, Num(monthly));
        _now = _now.AddHours(1);
        Assert.Equal(1.0, Num(monthly));
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", "The command \"myquests\" is not currently enabled on this server."), now);
        Assert.Equal(0.0, Num("getqueststatus[missing]"));
    }

    [Fact]
    public void Game_calendar()
    {
        _host.ExprServerTime = 0;
        Assert.Equal(10.0, Num("getgameyear[]"));
        Assert.Equal("Morningthaw", Text("getgamemonthname[]"));
        Assert.Equal(1.0, Num("getgameday[]"));
        Assert.Equal(7.0, Num("getgamehour[]"));
        Assert.Equal("Morntide-and-Half", Text("getgamehourname[]"));
        Assert.Equal(1.0, Num("getisday[]"));
        Assert.Equal(0.0, Num("getminutesuntilday[]"));
        Assert.Equal(GameCalendar.HourTicks * 5 / 60, Num("getminutesuntilnight[]"), 6);
        _host.ExprServerTime = GameCalendar.HourTicks * 6; // hour 13, Evensong-and-Half
        Assert.Equal(1.0, Num("getisnight[]"));
        Assert.Equal(1.0, Num("getminutesuntilday[]>10"));
        _host.ExprServerTime = GameCalendar.YearTicks * 2;
        Assert.Equal(12.0, Num("getgameyear[]"));
        Assert.Equal("Test World", Text("getworldname[]"));
    }

    [Fact]
    public void VTank_settings_and_state_through_the_meta_runner()
    {
        _control.Settings["EnableBuffing"] = "1";
        Assert.Equal(1.0, Num("vtgetsetting[EnableBuffing]"));
        Assert.Equal(1.0, Num("vtsetsetting[EnableBuffing,`0`]"));
        Assert.Equal("0", _control.Settings["EnableBuffing"]);
        Assert.Equal(1.0, Num("vtsetsetting[AttackDistance,12.5]"));
        Assert.Equal("12.5", _control.Settings["AttackDistance"]);
        Assert.Equal(0.0, Num("vtsetsetting[NoSuchSetting,1]"));
        Assert.Equal(1.0, Num("vtsetmetastate[Hunting]"));
        Assert.Equal("Hunting", Text("vtgetmetastate[]"));
        Assert.Equal(0.0, Num("uboptset[`Looter.Enabled`,True]"));
        Assert.Contains(_log, l => l.Contains("Looter.Enabled"));
    }

    [Fact]
    public void Unsupported_functions_give_zero_and_are_logged_once()
    {
        Assert.Equal(0.0, Num("spelldata[1]"));
        Assert.Equal(0.0, Num("netclients[]"));
        Assert.Equal(1.0, Num("getquestktprogress[stipendscollectedinamonth]<4 || 0"));
        Assert.Equal(2, _log.Count); // spelldata, netclients
        Num("spelldata[1]");
        Assert.Equal(2, _log.Count);
        Assert.True(MetaExpressionEngine.IsKnownFunction("spelldata"));
        Assert.False(MetaExpressionEngine.IsSupportedFunction("spelldata"));
        Assert.True(MetaExpressionEngine.IsSupportedFunction("uisetlabel"));
        Assert.True(MetaExpressionEngine.IsSupportedFunction("GetVar"));
    }

    private sealed class FakeControl : IMetaControl
    {
        public bool LegacyQuestStatus { get; set; }
        public Dictionary<string, string> Settings { get; } = new(StringComparer.OrdinalIgnoreCase) { ["AttackDistance"] = "10" };
        public string MetaState { get; private set; } = "Default";
        public bool SetMetaState(string state) { MetaState = state; return true; }
        public string? GetSetting(string name) => Settings.GetValueOrDefault(name);

        public bool SetSetting(string name, string value)
        {
            if (!Settings.ContainsKey(name)) return false;
            Settings[name] = value;
            return true;
        }
    }
}

public class ExpressionAppraisalTimeTests
{
    [Fact]
    public void Last_id_time_follows_appraisals()
    {
        var host = new FakeBotHost();
        using var world = new BotHostMetaWorld(host);
        var engine = new MetaExpressionEngine(world);
        double before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.Equal(0.0, engine.Evaluate("wobjectlastidtime[wobjectgetplayer[]]"));
        engine.Evaluate("setvar[assesstime,getunixtime[]]");
        host.RaiseAppraisal(new AcClient.Core.World.Appraisal.ItemAppraisal { Guid = FakeBotHost.Me });
        Assert.True((double)engine.Evaluate("wobjectlastidtime[wobjectgetplayer[]]") >= before);
        Assert.Equal(1.0, engine.Evaluate("wobjectlastidtime[wobjectgetplayer[]]>=getvar[assesstime]"));
    }
}
