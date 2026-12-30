# RynthSuite plugins

Virindi can run plugins written for [RynthCore](https://aelrynth.com/git/rynth/RynthCore). RynthCore
itself works inside the original 32-bit client, so it can't run here; Virindi offers plugins the same
interface instead (`src/AcClient.Core/Plugins/Rynth`).

What works:

- loading plugins, their start, turn each frame, login and logout
- chat: reading it, writing to it, hiding lines, plugin commands
- RynthCore's own bar and panels: Chat (with its filters and extra windows), Tracker, Status and Log
- windows a plugin draws itself (script windows), with Virindi's item and spell icons in them
- reading the game: the player, objects and their properties, packs, spells known and in effect, selection

- acting in the game: moving, fighting, casting, using and moving items, trading, shops

RynthChat, RynthTracker, RynthInventory, RynthAi, RynthLua, RynthNav, RynthVision, RynthOracle, RynthNet, RynthSort,
RynthDefective and the server plugins are the ones tried so far.

## The bar

With a plugin running, RynthCore's bar appears when you enter the world. The original launcher isn't
needed, and nothing is injected anywhere. Drag the dots to move it, right-click them for its size and
rows, and press a button to open or close that panel. The yellow button loads the plugins again from
disk. `/rynth` in chat puts the bar and panels away, and brings them back.

RynthChat's settings (its gear) have "Hide Virindi's chat": Enter then types in RynthChat's panel.

The panels keep their places and settings in the `rynth` folder of Virindi's data folder. Panels can't
leave the game window yet, and RynthCore's Discord relay and problem reports are left out. RynthTracker
keeps its running session where it does under RynthCore, in `%LOCALAPPDATA%\RynthCore\tracker`.

The panels are RynthCore's own code (`src/RynthUi/Engine`), changed as little as possible;
`src/RynthUi/Host` stands in for the parts that reached into the original client.

LifeTank uses the same tiles to walk round walls: on a route, when the straight way to the next waypoint
is blocked on the map, or the walk gets stuck, it follows the map's way round (Nav tab, Walking: "Walk round
walls"). Indoors, in dungeons and buildings, it doesn't need the tiles (RynthCore's NavData has no
dungeon maps): it goes doorway to doorway through the game's own rooms, read from the dat, and cuts
straight across wherever a body-wide line stays off the walls.

LifeTank's Nav tab, Travel, joins the two: type a place, pick the route to hunt on, then Go and hunt.
RynthNav takes the character there (portals, recalls, walking) while LifeTank holds off fighting and
the route (healing still steps in). On arrival the route is loaded and the macro hunts; if the trip
ends anywhere else the macro stops. `/lt travel <place> then <route>` does the same from chat or a
meta's chat command; `/lt travel stop` stops it.

## RynthInventory

`/ginv` opens its window: every character's items, searched by name, spell or rating. It knows a
character once you have entered the world with it here, and a chest or hook once you have opened it.

Built with [rynthsuite-virindi.patch](rynthsuite-virindi.patch) (run `git apply` in RynthSuite first),
it keeps its files in Virindi's data folder, under `rynth/plugins`, apart from the ones it keeps for
RynthCore. Built without it, it shares RynthCore's files in `%APPDATA%\RynthCore`.

## RynthAi

Its button on the bar opens its window: Run, the activity switches, the files in use and its menu.
`/ra` commands work in chat, such as `/ra start`, `/ra stop` and `/ra why`.

Only one macro controls the character. While LifeTank runs, RynthAi's moves, attacks, casts and stance
changes are refused, and its own "Yield to VTank" makes it wait. Stop LifeTank to use RynthAi.

`/vt`, `/ub` and `/mt` typed in Virindi's chat go to LifeTank and Mag-Tools. Put `/rynth` in front to
send one to RynthAi: `/rynth /vt opt set EnableCombat true`.

The gear opens its settings: pick a page, or type in the search box. A change is saved to the profile in
use straight away. `/rc settings` in chat does the same, with a page or a word to look for after it:
`/rc settings mana`. Right-click a setting to pin it to the My settings drawer on the window's right
edge; Ranges and Patrol have drawers on its left.

The skull opens Monsters: every monster it has fought or sees nearby, with its health, weakness and kills.
Set a priority, weapon, element, offhand, pet or debuffs on a row; gold means you set it. A monster's name
opens its detail page. Name rules at the top cover many monsters at once, such as every Olthoi. Scroll the
table sideways, or widen the window, for the debuffs.

The backpack opens Items: the weapons and consumables RynthAi may use, and mana stone tapping. It lists the
weapons in your pack when it makes a character's first profile; Add From Pack adds new ones later. To add one
item, click it in your bags or on your paperdoll (it lights up), then press Add Selected. Monsters offers the
weapons listed here.

Right-click the dashboard's Nav, Loot or Meta key, or type `/rc nav`, `/rc looteditor` or `/rc meta`
(each takes `show`, `hide` or `toggle`), for RynthAi's own editors:

- Nav: build a route step by step (waypoints where you stand, portals, recalls, waits, chat, jumps,
  vendors, NPCs) or press Record and walk it; its Follow and Patrol tabs too.
- Meta: the meta in use, its states and rules, each with its conditions and actions; Source shows it as text.
- Loot Editor: the loot profile's rules, with Add selected item for the item picked in your bags.

The compass on RynthCore's bar (or `/rc radar`) opens the Radar: the walls round you in a dungeon, with
the floors above and below dimmed, and every monster, player, NPC, portal, door and corpse near you as a
dot. Click a dot to select it; the wheel zooms; the gear has its settings and colours. Outdoors Virindi's own
map of the ground is behind the dots (the minimap's: sharp round you, coarser further out), turned with
the radar when it rotates; its gear has the switch and how strong it is.

The dashboard's Map button (or `/rc dungeonmap`) opens the Dungeon Map: the dungeon you're in, floor by floor, from RynthAi's
radar, with doors, creatures, portals and your route; it stays out of the way outdoors. World opens
Virindi's own world map (M does the same). `/ra acmaps` opens a window for
your own ACMAPS picture maps, which don't come with it: `/ra acmaps folder <path>` says where they are. The dashboard's Lua button, the bar's Lua button or `/rc lua` opens RynthLua's
window: its scripts with Run, Stop, Restart and Auto (start at login), each one's console, a line to run
Lua inside a running script, and an editor. Scripts are in Virindi's data folder, under
`rynth/suite/RynthLua/Scripts`; `/lua` in chat has RynthLua's own commands. The bar's RynthNav button opens
RynthNav's window: type a place, a dungeon, a town or coordinates, then Route (plan only), Go (walk there, using
portals and recalls) or Arrow (a pointer to follow), and its Atlas of places; `/rnav` in chat has its commands
(`/rnav route <place>`, `/rnav help`). It walks on its baked tiles, which are in Virindi's data folder under
`rynth/navdata`: copy a RynthCore install's `NavData` folder there (about 4.5 GB), once. RynthNav keeps its
own files (recalls it learns, portals, saved routes) in that folder too, and its settings in
`rynth/plugins/rynthnav.json`. The bar's eye button opens RynthVision's Vision window: the radar's range as a
ring round you, unclimbable slopes in red and water you can't cross in blue (marked on the ground in the 3D
view, from the dat files Virindi reads), its markers, and its Dungeon Light, which lifts the light in a
dungeon to at least the strength you choose (off until you switch it on). `/rv` in chat has its commands
(`/rv light help`, `/rv mark help`). Its settings and markers are in `rynth/plugins`. RynthOracle (after
Oracle of Dereth by Advis Eveldan) opens from its bar button or `/ro`: your quest flags against its quest list
(read with `/myquests`), quest timers, character status, augmentations and luminance, society, titles,
cantrips, Void timers and the fellowship. Its Skills, Attributes and Progress tabs hold RynthCore's Skills panel,
fed from Virindi's character sheet: each skill, attribute and vital with its buffed and base value, the XP for
the next raise, +1 / +10 / +100 / Max raises and training with skill credits (sent as Virindi's own raises), its
buffs with time left, and the XP planner. A vital's buffed maximum shows as its base, luminance isn't shown yet,
and Aelrynth's skill mastery isn't in Virindi. Its quest-list update, wiki feed and Ask
AI stay off until you switch them on. The wiki feed reads tethana.tycel.me, or asheron.fandom.com when that can't be reached. Its files are in `rynth/plugins` (`rynthoracle.json`, `RynthOracle`). Choose its files in the drawer on its left edge. RynthCore's settings for the original client (hiding its windows, borderless, frame limits) are
left out.

It must be built with [rynthsuite-virindi.patch](rynthsuite-virindi.patch): without it, it reads the
original client's memory at fixed addresses, and Virindi refuses to load it. Its files are in Virindi's
data folder, under `rynth`, apart from the ones it keeps for RynthCore.

## Server plugins

[RynthServers](https://aelrynth.com/git/rynth/RynthServers) has a plugin for each of several servers (RynthColdeve,
RynthDreamWeave, RynthILT and so on). Virindi loads one only on its own server, told by the address you connect to or
the name the server gives itself; `/plugins` lists the others as not loaded here. The tower button on the bar, or
`/rserver`, opens its window. RynthILT's pages, which RynthCore shows in its Mini Remote, are tabs of a window named
Infinite Leaftide. RynthThreads (gem crafting) loads on DreamWeave.

Build them with [rynthservers-virindi.patch](rynthservers-virindi.patch), RynthServers cloned beside RynthCore and
RynthSuite: it keeps their files in Virindi's data folder, ties RynthThreads to DreamWeave, and leaves out RynthDreamWeave's
Character panel, which closed Virindi's Character window to open itself. That window shows the same: on DreamWeave the
experience to the next level goes on past 275. Plugins can read the character's skills and costs, not spend experience.

Not in Virindi: RynthCore's web panels, its choice of server by hand, and RynthILT's Bounties and Guardian panels.

## RynthNet, RynthSort and RynthDefective

- RynthNet links the clients running on this computer (nothing goes over the network). RynthCore clients of the same
  Windows user that run RynthNet are linked too.
- RynthSort (`/rsort`) sorts items into your packs by rules. Auto-sort is off until you switch it on.
- RynthDefective (`/rdef`) is an item bar over the game's 18 shortcut slots and slots of its own, with a weapon picker,
  a Selection window, and an Appraisal window that a middle-click on something opens. Drag items onto it from your
  pack. Its slots' keys can't be set from it: set the quick bar's in Options, Key Bindings. Its Game Panels buttons open
  Virindi's windows; those for spells on you and character information do nothing.

## Adding one

Plugins are programs and can do anything on your computer that you can, so only add ones you trust.

Each goes in a folder of its own beside `Virindi.exe`, with the DLLs it was built with:
`plugins/RynthChat/RynthCore.Plugin.RynthChat.dll`. They load when you enter the world. Type
`/plugins` in chat to see which are running, and why any isn't.

The DLLs released for the original client are 32-bit and won't load. With RynthCore and RynthSuite
cloned side by side, build a 64-bit one from the RynthSuite folder. Clone RynthSuite from
`https://aelrynth.com/git/rynth/RynthSuite`, where its newest releases are (tested with 2026.12.26.1;
the GitHub copy stops at 2026.12.12.2 and has no Nav or Meta windows):

```powershell
dotnet build Plugins\RynthCore.Plugin.RynthChat -c Release -p:PublishAot=false -p:PlatformTarget=x64 -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:SelfContained=false --output out\RynthChat
```

RynthLua also needs its Lua engine (MoonSharp, from NuGet) beside it: add
`-p:CopyLocalLockFileAssemblies=true`, so `MoonSharp.Interpreter.dll` lands in its folder. RynthNav needs
the same, for DotRecast's two DLLs (its path finder).
