using System.Numerics;
using AcClient.Core.Messages;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Inventory;
using AcClient.Core.World.Map;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Automation.VTank.Expressions;

/// <summary>UB's game functions: the character, spells, places, world objects, actions, chat, fellowship, quests, calendar and VTank control.</summary>
internal static partial class MetaFunctions
{
    private static void Game(Action<string, int, int, Func<MetaCall, object>> add)
    {
        // ---- character properties (AC property ids)
        add("getcharintprop", 1, 1, c => (object?)c.World.CharacterInt(c.UInt(0)) ?? MetaValue.Zero);
        add("getcharquadprop", 1, 1, c => (object?)c.World.CharacterInt64(c.UInt(0)) ?? MetaValue.Zero);
        add("getchardoubleprop", 1, 1, c => (object?)c.World.CharacterDouble(c.UInt(0)) ?? MetaValue.Zero);
        add("getcharboolprop", 1, 1, c => (object?)c.World.CharacterBool(c.UInt(0)) ?? MetaValue.Zero);
        add("getcharstringprop", 1, 1, c => (object?)c.World.CharacterString(c.UInt(0)) ?? MetaValue.Zero);

        // ---- vitals (1 health, 2 stamina, 3 mana), skills, attributes (1-6)
        add("getcharvital_base", 1, 1, c => c.World.VitalBase(c.Int(0)));
        add("getcharvital_current", 1, 1, c => c.World.VitalCurrent(c.Int(0)));
        add("getcharvital_buffedmax", 1, 1, c => c.World.VitalMax(c.Int(0)));
        add("getcharskill_traininglevel", 1, 1, c => c.World.SkillTraining(c.UInt(0)));
        add("getcharskill_base", 1, 1, c => c.World.SkillBase(c.UInt(0)));
        add("getcharskill_buffed", 1, 1, c => c.World.SkillBuffed(c.UInt(0)));
        add("getcharattribute_base", 1, 1, c => c.World.AttributeBase(c.Int(0)));
        add("getcharattribute_buffed", 1, 1, c => c.World.AttributeBuffed(c.Int(0)));
        add("getcharburden", 0, 0, c =>
        {
            // Burden as a percent of what the character can carry.
            double capacity = World.Inventory.Burden.Capacity(c.World.AttributeBuffed(1), c.World.CharacterInt(World.Inventory.Burden.AugmentationProperty) ?? 0);
            int burden = c.World.CharacterInt(Prop.Int.EncumbranceVal) ?? 0;
            return capacity <= 0 ? 0.0 : Math.Round(burden * 100.0 / capacity);
        });
        add("vitae", 0, 0, c => c.World.VitaePercent);
        add("getcharvitae", 0, 0, c => c.World.VitaePercent);
        add("getcombatstate", 0, 0, c => CombatStateName(c.World.CombatMode));
        add("setcombatstate", 1, 1, c =>
        {
            var mode = ParseCombatState(c.Arg(0)) ?? throw new MetaExpressionException($"\"{c.Str(0)}\" is not a combat state (peace, melee, missile, magic)");
            c.World.SetCombatMode(mode);
            return MetaValue.True;
        });
        add("getbusystate", 0, 0, _ => MetaValue.Zero); // the client doesn't track a busy count: always idle
        add("getequippedweapontype", 0, 0, WeaponType);

        // ---- motion and heading
        add("setmotion", 2, 2, c => SetMotion(c, c.Str(0), c.Bool(1)));
        add("getmotion", 1, 1, c => MetaValue.Bool(IsForward(c.Str(0)) && c.World.Steering.IsSteering));
        add("clearmotion", 0, 0, c => { c.World.Steering.Stop(); return MetaValue.True; });
        add("getheading", 1, 1, c => c.Wo(0)?.Position is { } p ? Degrees(p.Heading) : 0.0);
        add("getheadingto", 1, 1, c =>
        {
            if (c.World.Position is not { } me || c.Wo(0)?.Position is not { } there) return 0.0;
            var d = there.Global - me.Global;
            return Degrees(MathF.Atan2(d.X, d.Y));
        });

        // ---- spells
        add("getisspellknown", 1, 1, c => MetaValue.Bool(c.World.KnowsSpell(c.UInt(0))));
        add("getcancastspell_hunt", 1, 1, c => MetaValue.Bool(c.World.KnowsSpell(c.UInt(0))));
        add("getcancastspell_buff", 1, 1, c => MetaValue.Bool(c.World.KnowsSpell(c.UInt(0))));
        add("getspellexpiration", 1, 1, c => Remaining(c.World.SpellRemaining(c.UInt(0))));
        add("getspellexpirationbyname", 1, 1, c => c.World.SpellByName(c.Str(0)) is { } s ? Remaining(c.World.SpellRemaining(s.Id)) : 0.0);
        add("spellname", 1, 1, c => c.World.Spell(c.UInt(0))?.Name ?? "");
        add("getknownspells", 0, 0, c => new MetaList(c.World.KnownSpells.Select(id => (object)(double)id)));
        add("spelldata", 1, 1, SpellData);
        add("componentname", 1, 1, c => c.World.Component(c.UInt(0))?.Name ?? "");
        add("componentdata", 1, 1, ComponentData);

        // ---- where the player is
        add("getplayerlandcell", 0, 0, c => c.World.Position is { } p ? (double)p.Cell : 0.0);
        add("getplayerlandblock", 0, 0, c => c.World.Position is { } p ? (double)(p.Cell & 0xFFFF0000) : 0.0);
        add("getplayercoordinates", 0, 0, c => c.World.Position is { } p ? Coordinates(p) : MetaValue.Zero);
        add("isportaling", 0, 0, c => MetaValue.Bool(c.World.Portaling));

        // ---- coordinates
        add("coordinategetns", 1, 1, c => c.Coords(0).NorthSouth);
        add("coordinategetwe", 1, 1, c => c.Coords(0).EastWest);
        add("coordinategetz", 1, 1, c => c.Coords(0).Z);
        add("coordinatetostring", 1, 1, c => c.Coords(0).ToString());
        add("coordinateparse", 1, 1, c => (object?)ParseCoordinates(c.Str(0)) ?? MetaValue.Zero);
        add("coordinatedistancewithz", 2, 2, c => c.Coords(0).DistanceTo(c.Coords(1), withZ: true));
        add("coordinatedistanceflat", 2, 2, c => c.Coords(0).DistanceTo(c.Coords(1), withZ: false));

        // ---- one world object
        add("wobjectisvalid", 1, 1, c => MetaValue.Bool(c.Arg(0) is MetaObject o && c.World.Find(o.Id) is not null));
        add("wobjectgetname", 1, 1, c => c.Wo(0)?.Name ?? "");
        add("wobjectgetid", 1, 1, c => (double)c.Obj(0).Id);
        add("wobjectgetobjectclass", 1, 1, c => c.Wo(0) is { } o ? MetaObjectClass.Of(o) : 0);
        add("wobjectgettemplatetype", 1, 1, c => c.Wo(0)?.WeenieClassId ?? 0u);
        add("wobjectgetphysicscoordinates", 1, 1, c => c.Wo(0)?.Position is { } p ? Coordinates(p) : MetaValue.Zero);
        add("wobjectgethealth", 1, 1, c => c.World.Health(c.Obj(0).Id) is { } f ? (double)f : -1.0);
        add("wobjectgetintprop", 2, 3, c => (object?)ObjectInt(c, c.Obj(0).Id, c.UInt(1)) ?? (c.Has(2) ? c.Arg(2) : MetaValue.Zero));
        add("wobjectgetdoubleprop", 2, 3, c => (object?)c.World.Appraisal(c.Obj(0).Id)?.Float(c.UInt(1)) ?? (c.Has(2) ? c.Arg(2) : MetaValue.Zero));
        add("wobjectgetboolprop", 2, 3, c => c.World.Appraisal(c.Obj(0).Id) is { } a && a.Bools.TryGetValue(c.UInt(1), out bool b) ? MetaValue.Bool(b) : c.Has(2) ? c.Arg(2) : MetaValue.Zero);
        add("wobjectgetstringprop", 2, 3, c => (object?)ObjectString(c, c.Obj(0).Id, c.UInt(1)) ?? (c.Has(2) ? c.Arg(2) : MetaValue.Zero));
        add("wobjectlastidtime", 1, 1, c => c.World.AppraisedAt(c.Obj(0).Id) is { } at ? (double)at.ToUnixTimeSeconds() : 0.0);
        add("wobjecthasdata", 1, 1, c => MetaValue.Bool(c.World.Appraisal(c.Obj(0).Id) is not null));
        add("wobjectrequestdata", 1, 1, c => { c.World.RequestAppraisal(c.Obj(0).Id); return MetaValue.True; });
        add("wobjectgetisdooropen", 1, 1, c => MetaValue.Bool(c.Wo(0) is { IsEthereal: true }));
        add("wobjectisdooropen", 1, 1, c => MetaValue.Bool(c.Wo(0) is { IsEthereal: true }));
        add("wobjectgetspellids", 1, 1, c => new MetaList((c.World.Appraisal(c.Obj(0).Id)?.Spells ?? []).Select(s => (object)(double)(s & ~ItemAppraisal.ActiveEnchantment))));
        add("wobjectgetactivespellids", 1, 1, c => new MetaList((c.World.Appraisal(c.Obj(0).Id)?.Spells ?? [])
            .Where(s => (s & ItemAppraisal.ActiveEnchantment) != 0).Select(s => (object)(double)(s & ~ItemAppraisal.ActiveEnchantment))));

        // ---- finding world objects (0 when there is none)
        add("wobjectgetselection", 0, 0, c => c.World.Selected is { } s and not 0 ? new MetaObject(s) : MetaValue.Zero);
        add("wobjectgetplayer", 0, 0, c => c.World.Player is { } p ? new MetaObject(p.Guid) : MetaValue.Zero);
        add("wobjectgetopencontainer", 0, 0, c => c.World.OpenContainer is { } o and not 0 ? new MetaObject(o) : MetaValue.Zero);
        add("wobjectfindbyid", 1, 1, c => c.World.Find(c.UInt(0)) is { } o ? new MetaObject(o.Guid) : MetaValue.Zero);
        add("wobjectfindnearestmonster", 0, 0, c => Nearest(c, o => MetaObjectClass.Of(o) == MetaObjectClass.Monster));
        add("wobjectfindnearestdoor", 0, 0, c => Nearest(c, o => o.IsDoor));
        add("wobjectfindnearestbyobjectclass", 1, 1, c => { int k = c.Int(0); return Nearest(c, o => MetaObjectClass.Of(o) == k); });
        add("wobjectfindnearestbytemplatetype", 1, 1, c => { uint t = c.UInt(0); return Nearest(c, o => o.WeenieClassId == t); });
        add("wobjectfindnearestbynameandobjectclass", 2, 2, c =>
        {
            int k = c.Int(0);
            string rx = c.Str(1);
            return Nearest(c, o => MetaObjectClass.Of(o) == k && c.Engine.IsMatch(rx, o.Name));
        });
        add("wobjectfindininventorybytemplatetype", 1, 1, c => { uint t = c.UInt(0); return First(c.World.Carried.Where(o => o.WeenieClassId == t)); });
        add("wobjectfindininventorybyname", 1, 1, c => { string n = c.Str(0); return First(c.World.Carried.Where(o => o.Name.Equals(n, StringComparison.OrdinalIgnoreCase))); });
        add("wobjectfindininventorybynamerx", 1, 1, c => { string rx = c.Str(0); return First(c.World.Carried.Where(o => c.Engine.IsMatch(rx, o.Name))); });
        add("wobjectfindallbyobjectclass", 1, 1, c => { int k = c.Int(0); return All(c, InWorld(c).Where(o => MetaObjectClass.Of(o) == k)); });
        add("wobjectfindallbytemplatetype", 1, 1, c => { uint t = c.UInt(0); return All(c, InWorld(c).Where(o => o.WeenieClassId == t)); });
        add("wobjectfindallbynamerx", 1, 1, c => { string rx = c.Str(0); return All(c, InWorld(c).Where(o => c.Engine.IsMatch(rx, o.Name))); });
        add("wobjectfindallbynameandobjectclass", 2, 2, c =>
        {
            int k = c.Int(0);
            string rx = c.Str(1);
            return All(c, InWorld(c).Where(o => MetaObjectClass.Of(o) == k && c.Engine.IsMatch(rx, o.Name)));
        });
        add("wobjectfindallmonsters", 0, 0, c => All(c, InWorld(c).Where(o => MetaObjectClass.Of(o) == MetaObjectClass.Monster)));
        // UB's own names for the landscape (around you) and inventory searches.
        add("wobjectfindalllandscapebyobjectclass", 1, 1, c => { int k = c.Int(0); return All(c, InWorld(c).Where(o => MetaObjectClass.Of(o) == k)); });
        add("wobjectfindalllandscapebytemplatetype", 1, 1, c => { uint t = c.UInt(0); return All(c, InWorld(c).Where(o => o.WeenieClassId == t)); });
        add("wobjectfindalllandscapebynamerx", 1, 1, c => { string rx = c.Str(0); return All(c, InWorld(c).Where(o => c.Engine.IsMatch(rx, o.Name))); });
        add("wobjectfindallinventory", 0, 0, c => new MetaList(c.World.Carried.OrderBy(o => o.Guid).Select(Ref)));
        add("wobjectfindallinventorybytemplatetype", 1, 1, c => { uint t = c.UInt(0); return new MetaList(c.World.Carried.Where(o => o.WeenieClassId == t).OrderBy(o => o.Guid).Select(Ref)); });
        add("wobjectfindallinventorybyname", 1, 1, c => { string n = c.Str(0); return new MetaList(c.World.Carried.Where(o => o.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).OrderBy(o => o.Guid).Select(Ref)); });
        add("wobjectfindallinventorybynamerx", 1, 1, c => { string rx = c.Str(0); return new MetaList(c.World.Carried.Where(o => c.Engine.IsMatch(rx, o.Name)).OrderBy(o => o.Guid).Select(Ref)); });
        add("wobjectfindallininventorybytemplatetype", 1, 1, c => { uint t = c.UInt(0); return new MetaList(c.World.Carried.Where(o => o.WeenieClassId == t).Select(Ref)); });
        add("wobjectfindallininventorybyname", 1, 1, c => { string n = c.Str(0); return new MetaList(c.World.Carried.Where(o => o.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(Ref)); });
        add("wobjectfindallininventorybynamerx", 1, 1, c => { string rx = c.Str(0); return new MetaList(c.World.Carried.Where(o => c.Engine.IsMatch(rx, o.Name)).Select(Ref)); });
        add("wobjectfindallbycontainer", 1, 1, c =>
        {
            if (c.Arg(0) is not MetaObject box) return new MetaList(); // nothing open: an empty list
            return new MetaList(c.World.Objects.Where(o => o.ContainerId == box.Id).OrderBy(o => o.Guid).Select(Ref));
        });

        // ---- inventory counts
        add("getfreeitemslots", 0, 1, c => c.Has(0) ? FreeSlots(c, c.Obj(0).Id) : c.World.FreeItemSlots);
        add("getfreecontainerslots", 0, 1, c =>
        {
            uint box = c.Has(0) ? c.Obj(0).Id : c.World.Player?.Guid ?? 0;
            int cap = c.World.Find(box)?.Details.ContainersCapacity ?? (box == c.World.Player?.Guid ? c.World.CharacterInt(7) ?? PlayerInventory.DefaultSidePacks : 0);
            int used = c.World.Objects.Count(o => o.ContainerId == box && (o.Type & ItemType.Container) != 0);
            return Math.Max(0, cap - used);
        });
        add("getcontaineritemcount", 0, 1, c =>
        {
            uint box = c.Has(0) ? c.Obj(0).Id : c.World.Player?.Guid ?? 0;
            return c.World.Objects.Count(o => o.ContainerId == box);
        });
        add("getitemcountininventorybyname", 1, 1, c => { string n = c.Str(0); return Stack(c.World.Carried.Where(o => o.Name.Equals(n, StringComparison.OrdinalIgnoreCase))); });
        add("getitemcountininventorybynamerx", 1, 1, c => { string rx = c.Str(0); return Stack(c.World.Carried.Where(o => c.Engine.IsMatch(rx, o.Name))); });
        add("getinventorycountbytemplatetype", 1, 1, c => { uint t = c.UInt(0); return Stack(c.World.Carried.Where(o => o.WeenieClassId == t)); });

        // ---- actions
        add("actiontryselect", 1, 1, c => MetaValue.Bool(c.World.Select(c.Obj(0).Id)));
        add("actiontryuseitem", 1, 1, c => { c.World.Use(c.Obj(0).Id); return MetaValue.True; });
        add("actiontryapplyitem", 2, 2, c => { c.World.UseWithTarget(c.Obj(0).Id, c.Obj(1).Id); return MetaValue.True; });
        add("actiontrygiveitem", 2, 2, c =>
        {
            var item = c.Obj(0);
            int amount = c.World.Find(item.Id)?.Details.StackSize ?? 1;
            c.World.Give(c.Obj(1).Id, item.Id, Math.Max(1, amount));
            return MetaValue.True;
        });
        add("actiontrygiveprofile", 2, 2, c => MetaValue.Bool(Control(c)?.GiveProfile(c.Str(0), c.Str(1)) == true));
        add("actiontryequipanywand", 0, 0, c => MetaValue.Bool(EquipWand(c)));
        add("actiontrycastbyid", 1, 1, c => TryCast(c, c.UInt(0), null));
        add("actiontrycastbyidontarget", 2, 2, c => TryCast(c, c.UInt(0), c.Obj(1).Id));
        add("ustadd", 1, 1, c => { uint id = c.Obj(0).Id; if (!c.Engine.UstList.Contains(id)) c.Engine.UstList.Add(id); return MetaValue.True; });
        add("ustopen", 0, 0, c =>
        {
            if (FindUst(c) is not { } ust) return MetaValue.False;
            c.World.Use(ust.Guid);
            return MetaValue.True;
        });
        add("ustsalvage", 0, 0, c =>
        {
            if (FindUst(c) is not { } ust || c.Engine.UstList.Count == 0) return MetaValue.False;
            c.World.Salvage(ust.Guid, c.Engine.UstList.ToList());
            c.Engine.UstList.Clear();
            return MetaValue.True;
        });

        // ---- chat and screen
        add("chatbox", 1, 1, c => { c.World.ChatBox(c.Str(0)); return MetaValue.True; });
        add("chatboxpaste", 1, 1, c => MetaValue.Bool(c.World.PasteInChat(c.Str(0))));
        add("echo", 1, 2, c => { c.World.Echo(c.Str(0), c.Int(1, 0)); return MetaValue.True; });
        add("statushud", 2, 2, c => { c.Engine.SetStatusHud(c.Str(0), c.Str(1), -1); return MetaValue.True; });
        add("statushudcolored", 3, 3, c => { c.Engine.SetStatusHud(c.Str(0), c.Str(1), c.Int(2)); return MetaValue.True; });

        // ---- windows a meta made (Create View); a control that isn't there is 0, and changing it does nothing
        add("uigetcontrol", 2, 2, c => c.Engine.Control?.Views?.Find(c.Str(0))?.Find(c.Str(1)) ?? MetaValue.Zero);
        add("uisetlabel", 2, 2, c =>
        {
            if (c.Arg(0) is not Meta.MetaViewControl control) return MetaValue.False;
            c.Engine.Control?.Views?.SetText(control, c.Str(1));
            return MetaValue.True;
        });
        add("uisetvisible", 2, 2, c =>
        {
            if (c.Arg(0) is not Meta.MetaViewControl control) return MetaValue.False;
            c.Engine.Control?.Views?.SetVisible(control, c.Bool(1));
            return MetaValue.True;
        });
        add("uiviewexists", 1, 1, c => MetaValue.Bool(c.Engine.Control?.Views?.Find(c.Str(0)) is not null));
        add("uiviewvisible", 1, 1, c => MetaValue.Bool(c.Engine.Control?.Views?.Find(c.Str(0)) is { Visible: true }));

        // ---- fellowship
        add("getfellowshipstatus", 0, 0, c => MetaValue.Bool(c.World.Fellowship is not null));
        add("getfellowstatus", 0, 0, c => MetaValue.Bool(c.World.Fellowship is not null));
        add("getfellowshipname", 0, 0, c => c.World.Fellowship?.Name ?? "");
        add("getfellowshipcount", 0, 0, c => c.World.Fellowship?.Members.Count ?? 0);
        add("getfellowshipleaderid", 0, 0, c => c.World.Fellowship?.Leader ?? 0u);
        add("getfellowid", 1, 1, c => c.World.Fellowship is { } f && c.Int(0) is var i && i >= 0 && i < f.Members.Count ? f.Members[i].Guid : 0u);
        add("getfellowname", 1, 1, c => c.World.Fellowship is { } f && c.Int(0) is var i && i >= 0 && i < f.Members.Count ? f.Members[i].Name : "");
        add("getfellowshiplocked", 0, 0, c => MetaValue.Bool(c.World.Fellowship?.Locked ?? false));
        add("getfellowshipisleader", 0, 0, c => MetaValue.Bool(c.World.Fellowship is { } f && f.Leader == c.World.Player?.Guid));
        add("getfellowshipisopen", 0, 0, c => MetaValue.Bool(c.World.Fellowship?.Open ?? false));
        add("getfellowshipisfull", 0, 0, c => MetaValue.Bool(c.World.Fellowship is { } f && f.Members.Count >= FellowshipSize));
        add("getfellowshipcanrecruit", 0, 0, c => MetaValue.Bool(c.World.Fellowship is { } f && f.Members.Count < FellowshipSize
            && (f.Open || f.Leader == c.World.Player?.Guid)));
        add("getfellownames", 0, 0, c => new MetaList((c.World.Fellowship?.Members ?? []).Select(m => (object)m.Name)));
        add("getfellowids", 0, 0, c => new MetaList((c.World.Fellowship?.Members ?? []).Select(m => (object)(double)m.Guid)));

        // ---- quests (from the @myquests log)
        add("getqueststatus", 1, 1, c =>
        {
            var log = c.World.Quests;
            if (log is null) return MetaValue.False;
            var q = log.Find(c.Str(0));
            var now = new DateTimeOffset(DateTime.SpecifyKind(c.Engine.Clock(), DateTimeKind.Utc));
            if (c.Engine.Control?.LegacyQuestStatus == true)
                return MetaValue.Bool(q is { Solves: > 0 } &&
                    (q.Cooldown <= TimeSpan.Zero || q.StatusAt(now) != QuestStatus.Ready));

            // UtilityBelt returns 1 when the quest can be done: its timer has run out, or it isn't in
            // the list (once there is a list). What is known holds while the list is asked for again.
            if (log.ServerDisabled) return MetaValue.False;
            if (q is null) return MetaValue.Bool(log.HasQuestData);
            return MetaValue.Bool(q.IsReadyAsUtilityBelt(now));
        });
        add("testquestflag", 1, 1, c => MetaValue.Bool(Quests(c).Find(c.Str(0)) is not null));
        add("isrefreshingquests", 0, 0, c => MetaValue.Bool(c.World.Quests?.Refreshing ?? false));
        add("getquestktprogress", 1, 1, c => Quests(c).Find(c.Str(0))?.Solves ?? 0);
        add("getquestktrequired", 1, 1, c => Quests(c).Find(c.Str(0))?.MaxSolves ?? 0);

        // ---- world and game calendar
        add("getworldname", 0, 0, c => c.World.WorldName);
        add("getaccounthash", 0, 0, c => c.World.Account is { Length: > 0 } account ? AccountHash(account) : "");
        add("netclients", 0, 1, NetClients);
        add("getgameticks", 0, 0, c => Calendar(c).Ticks);
        add("getgameyear", 0, 0, c => Calendar(c).Year);
        add("getgamemonth", 0, 0, c => Calendar(c).Month);
        add("getgamemonthname", 0, 0, c => GameCalendar.MonthName(Calendar(c).Month));
        add("getgameday", 0, 0, c => Calendar(c).Day);
        add("getgamehour", 0, 0, c => Calendar(c).Hour);
        add("getgamehourname", 0, 0, c => GameCalendar.HourName(Calendar(c).Hour));
        add("getisday", 0, 0, c => MetaValue.Bool(Calendar(c).IsDay));
        add("getisnight", 0, 0, c => MetaValue.Bool(!Calendar(c).IsDay));
        add("getminutesuntilday", 0, 0, c => Calendar(c).MinutesUntilDay);
        add("getminutesuntilnight", 0, 0, c => Calendar(c).MinutesUntilNight);

        // ---- VTank and UB control (through the meta runner)
        add("vtgetmetastate", 0, 0, c => Control(c)?.MetaState ?? "");
        add("vtsetmetastate", 1, 1, c => MetaValue.Bool(Control(c)?.SetMetaState(c.Str(0)) ?? false));
        add("vtgetsetting", 1, 1, c => SettingValue(Control(c)?.GetSetting(c.Str(0))));
        add("vtsetsetting", 2, 2, c => MetaValue.Bool(Control(c)?.SetSetting(c.Str(0), SettingText(c, 1)) ?? false));
        add("uboptget", 1, 1, c => SettingValue(Control(c)?.GetUbOption(c.Str(0))));
        add("uboptset", 2, 2, c =>
        {
            if (Control(c) is not { } control) return MetaValue.False;
            if (control.SetUbOption(c.Str(0), SettingText(c, 1))) return MetaValue.True;
            c.Engine.Report($"Meta expressions: UB option \"{c.Str(0)}\" is not known to this client; uboptset[] did nothing.");
            return MetaValue.False;
        });
    }

    private const int FellowshipSize = 9;

    // ---- helpers

    private static object Ref(WorldObject o) => new MetaObject(o.Guid);

    private static object First(IEnumerable<WorldObject> found) => found.OrderBy(o => o.Guid).FirstOrDefault() is { } o ? new MetaObject(o.Guid) : MetaValue.Zero;

    private static IEnumerable<WorldObject> InWorld(MetaCall c)
    {
        uint me = c.World.Player?.Guid ?? 0;
        return c.World.Objects.Where(o => o.Guid != me && o.IsInWorld);
    }

    private static float Distance(Position a, Position b) => Vector3.Distance(a.Global, b.Global);

    private static object Nearest(MetaCall c, Func<WorldObject, bool> match)
    {
        if (c.World.Position is not { } me) return MetaValue.Zero;
        WorldObject? best = null;
        float bestDistance = float.MaxValue;
        foreach (var o in InWorld(c))
        {
            if (o.Position is not { } p || !match(o)) continue;
            float d = Distance(me, p);
            if (d < bestDistance) { best = o; bestDistance = d; }
        }
        return best is null ? MetaValue.Zero : new MetaObject(best.Guid);
    }

    /// <summary>Nearest first, like UB's wobjectfindall*.</summary>
    private static MetaList All(MetaCall c, IEnumerable<WorldObject> found)
    {
        var me = c.World.Position;
        var ordered = me is { } p ? found.OrderBy(o => o.Position is { } q ? Distance(p, q) : float.MaxValue) : found.OrderBy(o => o.Guid);
        return new MetaList(ordered.Select(Ref));
    }

    private static double Stack(IEnumerable<WorldObject> items) => items.Sum(o => o.Details.StackSize ?? 1);

    private static int FreeSlots(MetaCall c, uint box)
    {
        int cap = c.World.Find(box)?.Details.ItemsCapacity ?? 0;
        int used = c.World.Objects.Count(o => o.ContainerId == box && (o.Type & ItemType.Container) == 0);
        return Math.Max(0, cap - used);
    }

    private static int? ObjectInt(MetaCall c, uint id, uint key)
    {
        if (c.World.Appraisal(id)?.Int(key) is { } v) return v;
        if (c.World.Find(id) is not { } o) return null;
        return key switch
        {
            Prop.Int.ItemType => (int)o.Type,
            Prop.Int.EncumbranceVal => o.Details.Burden,
            Prop.Int.ValidLocations => (int)o.Details.ValidLocations,
            Prop.Int.MaxStackSize => o.Details.MaxStackSize,
            Prop.Int.StackSize => o.Details.StackSize,
            10 => (int)o.Details.CurrentWieldedLocation,
            19 => o.Details.Value,
            _ => null,
        };
    }

    private static string? ObjectString(MetaCall c, uint id, uint key)
    {
        if (c.World.Appraisal(id)?.String(key) is { } s) return s;
        return key == Prop.Str.Name ? c.World.Find(id)?.Name : null;
    }

    private static double Degrees(float radians)
    {
        double d = radians * 180.0 / Math.PI % 360.0;
        return d < 0 ? d + 360 : d;
    }

    private static double Remaining(double? seconds) => seconds is { } s ? (double.IsInfinity(s) ? double.MaxValue : s) : 0.0;

    internal static MetaCoordinates Coordinates(Position p)
    {
        var map = MapCoordinates.FromGlobal(p.Global);
        return new MetaCoordinates(Math.Round(map.NorthSouth, 4), Math.Round(map.EastWest, 4), Math.Round(p.Local.Z / MapCoordinates.MetresPerUnit, 6));
    }

    /// <summary>"12.3N, 45.6E" (optionally a third number, the height in map units), or null.</summary>
    internal static MetaCoordinates? ParseCoordinates(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 3) return null;
        string flat = parts.Length >= 2 ? parts[0] + ", " + parts[1] : parts[0];
        if (!MapCoordinates.TryParse(flat, out var map)) return null;
        double z = 0;
        if (parts.Length == 3 && !MetaValue.TryNumber(parts[2].TrimEnd('Z', 'z'), out z)) return null;
        return new MetaCoordinates(map.NorthSouth, map.EastWest, z);
    }

    private static string CombatStateName(CombatMode mode) => mode switch
    {
        CombatMode.Melee => "Melee",
        CombatMode.Missile => "Missile",
        CombatMode.Magic => "Magic",
        _ => "Peace",
    };

    private static CombatMode? ParseCombatState(object value)
    {
        if (value is double d) return d switch { 1 => CombatMode.NonCombat, 2 => CombatMode.Melee, 4 => CombatMode.Missile, 8 => CombatMode.Magic, _ => null };
        return MetaValue.ToText(value).Trim().ToLowerInvariant() switch
        {
            "peace" or "noncombat" or "none" => CombatMode.NonCombat,
            "melee" => CombatMode.Melee,
            "missile" => CombatMode.Missile,
            "magic" => CombatMode.Magic,
            var s when MetaValue.TryNumber(s, out double n) => ParseCombatState(n),
            _ => null,
        };
    }

    private static bool IsForward(string motion) => motion.Trim().Equals("forward", StringComparison.OrdinalIgnoreCase) || motion.Trim() == "1";

    private static object SetMotion(MetaCall c, string motion, bool on)
    {
        if (!IsForward(motion))
        {
            c.Engine.Report($"Meta expressions: setmotion[] only moves Forward in this client; \"{motion}\" did nothing.");
            return MetaValue.False;
        }
        var steering = c.World.Steering;
        if (!on) { steering.Stop(); return MetaValue.True; }
        float heading = c.World.Position?.Heading ?? 0f;
        steering.Steer(heading, run: true);
        return MetaValue.True;
    }

    private static bool EquipWand(MetaCall c)
    {
        uint me = c.World.Player?.Guid ?? 0;
        if (c.World.Carried.Any(o => (o.Type & ItemType.Caster) != 0 && o.WielderId == me && me != 0)) return true;
        if (c.World.Carried.FirstOrDefault(o => (o.Type & ItemType.Caster) != 0) is not { } wand) return false;
        c.World.Wield(wand.Guid, EquipMask.Held);
        return false;
    }

    /// <summary>1 casting began, 0 not yet (getting into magic stance first), 2 can't (spell unknown).</summary>
    private static object TryCast(MetaCall c, uint spell, uint? target)
    {
        if (!c.World.KnowsSpell(spell)) return 2.0;
        if (c.World.CombatMode != CombatMode.Magic)
        {
            if (!EquipWand(c) && !c.World.Carried.Any(o => (o.Type & ItemType.Caster) != 0)) return 2.0;
            c.World.SetCombatMode(CombatMode.Magic);
            return 0.0;
        }
        c.World.Cast(spell, target);
        return 1.0;
    }

    private static WorldObject? FindUst(MetaCall c) =>
        c.World.Carried.FirstOrDefault(o => MetaObjectClass.Of(o) == MetaObjectClass.Ust);

    private static QuestLog Quests(MetaCall c) => c.World.Quests ?? EmptyQuests;
    private static readonly QuestLog EmptyQuests = new();

    private static GameCalendar Calendar(MetaCall c) => new(c.World.ServerTime);

    private static IMetaControl? Control(MetaCall c)
    {
        if (c.Engine.Control is null) c.Engine.Report($"Meta expressions: {c.Name}[] needs the meta runner, and none is attached; it gives 0.");
        return c.Engine.Control;
    }

    private static string SettingText(MetaCall c, int i) => c.Arg(i) is double d ? MetaValue.FormatNumber(d) : c.Str(i);

    private static object SettingValue(string? text) =>
        text is null ? MetaValue.Zero : MetaValue.TryNumber(text, out double n) && !text.Equals("true", StringComparison.OrdinalIgnoreCase) && !text.Equals("false", StringComparison.OrdinalIgnoreCase) ? n : text;
}
