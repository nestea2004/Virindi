# Virindi

**Virindi is a new Asheron's Call client for ACE servers, built from scratch in C# on Godot 4.**

It plays the game you know: the same world, drawn from your own `.dat` files, on any
[ACEmulator](https://github.com/ACEmulator/ACE) server. The interface is new. It is laid out
like a modern MMO, with unit frames, action bars, a minimap, rebindable keys and hover cards,
and it is drawn in the [ACUI](https://github.com/gvbz/ACUI) art style. Two macros run inside it:
**LifeTank**, rebuilt in C#, and **RynthAi**, one of the [RynthSuite plugins](#plugins) it can load.

**[Download the latest pre-release](https://github.com/nestea2004/Virindi/releases)** (Windows, 64-bit) or
[build it yourself](#getting-started). See [what's new in 0.5.6](#new-in-056).

![Holtburg, drawn from the retail dat files](docs/images/holtburg.jpg)

> Virindi is a work in progress made by players, for players. It is not affiliated with or
> endorsed by Turbine, Warner Bros. or the ACEmulator project. You need your own copy of the
> game's dat files. Some features have only been tried offline so far: the
> [in-game checklist](docs/in-game-checklist.md) lists them.

---

## Contents

- [Screenshots](#screenshots)
- [New in 0.5.6](#new-in-056)
- [Features](#features)
- [LifeTank](#lifetank)
- [VirindiTank files](#virinditank-files)
- [Mag-Tools](#mag-tools)
- [Plugins](#plugins)
- [Getting started](#getting-started)
- [Controls](#controls)
- [Project layout](#project-layout)
- [Development](#development)
- [Protocol notes](#protocol-notes)
- [Credits and licences](#credits-and-licences)

---

## Screenshots

These are taken from the client's offline previews, which draw the real world and windows from the dat
files using sample characters and items.

| Holtburg at night, lit by its own lamps | Creatures casting shadows in a cellar |
| --- | --- |
| ![Holtburg at night](docs/images/holtburg-night.jpg) | ![Drudges casting shadows in a red brick cellar](docs/images/dungeon-shadows.jpg) |

**The world map** is Dereth itself in 3D, drawn live from your game files.

![The world map around Holtburg, seen at a slant](docs/images/world-map.jpg)

**The route plotter:** click a route on a dungeon's floor plan and LifeTank walks it.

![A route drawn through a dungeon's floor plan](docs/images/route-plotter.jpg)

| Character sheet, here past level 275 | Spellbook, showing Tethana's own Fellowship spells |
| --- | --- |
| ![Character sheet](docs/images/character-sheet.jpg) | ![Spellbook](docs/images/spellbook.jpg) |
| **Skills** | **Quest log** |
| ![Skills](docs/images/skills.jpg) | ![Quest log](docs/images/quest-log.jpg) |

**Items:** everything about a piece laid out in its own place, and next to what you're wearing.

| Examining | Comparing |
| --- | --- |
| ![Item examine window](docs/images/examine.jpg) | ![Two weapons compared](docs/images/item-compare.jpg) |

**Inventory:** the paperdoll, all your packs shown as one bag, ground containers and a quick bar.

![Inventory](docs/images/inventory.jpg)

**LifeTank**, the built-in macro:

| Main | Navigation |
| --- | --- |
| ![LifeTank main page](docs/images/lifetank-main.jpg) | ![LifeTank navigation](docs/images/lifetank-nav.jpg) |
| **Combat** | **Loot** |
| ![LifeTank combat](docs/images/lifetank-combat.jpg) | ![LifeTank loot](docs/images/lifetank-loot.jpg) |

| Mag-Tools | RynthAi and RynthCore's bar |
| --- | --- |
| ![Mag-Tools combat tracker](docs/images/mag-tools.jpg) | ![RynthAi's window](docs/images/rynthai.jpg) |

---

## New in 0.5.6

What [Pre-release 0.5.6](https://github.com/nestea2004/Virindi/releases/tag/v0.5.6) adds to 0.5.5. Most of it
is what the original client had and Virindi didn't yet.

| | |
| --- | --- |
| **Character options** | A Character page in Options for the settings the server keeps with your character: repeat attacks, auto-target, who may invite you, trade with you or swear to you, how fellowships share, what others see of you, and more. |
| **Options at character select** | The Options button (or F10) opens the settings before you enter the world. |
| **Deleting characters** | Delete a character at character select, and restore it while the server still keeps it. |
| **First-person view** | Scroll all the way in, or press Numpad `.` |
| **Camera keys** | Hold Numpad 4, 6, 8 or 2 to swing the camera smoothly, and Numpad `+` or `-` to zoom. Numpad 0 puts it back behind you. |
| **Character creation** | Every skill has a `+` and a `-`, so one you trained or specialized can be taken back a step for its credits. |
| **Selection keys** | T examines what you have selected. Home selects whoever attacked you last, Y your previous selection and U yourself. |
| **Auto-target** | Attacking with nothing selected picks the nearest enemy in sight. When the one you are fighting dies, the next is selected. A character option turns it off. |
| **Resting** | Sit (`,`), crouch (N) or lie down (`.`), to recover health and stamina faster. The same key, or moving, gets you up. |
| **Spellbook** | Delete Spell removes a spell from your spellbook, after asking. |
| **Sky and weather** | Options for daylight at any hour, no rain or snow, and no distance fog. |
| **Interface** | Lock the windows in place, and choose the chat's text size. |
| **Chat** | Says when a player near you is killed, and by what. `@age`, `@corpse`, `@consent`, `@allegiance info` and `@allegiance broadcast` (`@ab`) work, and `/lockui`, `/day` and `/framerate` are new. |

---

## Features

### The world
- **Landscape:** terrain with AC's own per-cell triangle split, terrain textures and blending,
  roads, water, and procedural scenery (trees, bushes, rocks) placed exactly as the retail client
  places it.
- **Buildings and dungeons:** buildings, their interiors and dungeons (EnvCells), and fixed
  objects, with collision against all of them.
- **Sky:** the sky, sun, clouds and weather follow Dereth's own calendar and time of day. Options can keep
  it daylight and turn off the weather or the distance fog.
- **Light:** the sun and ambient light from the sky table, as bright as the retail client shows them
  in shade and in sun; no shine on surfaces, and surfaces that glow (lava, portals, crystals) light themselves.
- **Dungeon light:** below ground there is no sun or sky, only a dim light, the torches and lamps
  with their own colours and reach, and a faint light around you (Options: Dungeon brightness).
- **Shadows:** the sun's outdoors and, below ground, those of players, creatures and items by the light you
  carry and the nearest torches and lamps.
- **Lighting levels:** Classic, Enhanced (soft contact shadows, glow, light shafts) and Ultra, which adds bounce light.
- **Rooms out of sight:** the game follows your view through doorways and doesn't draw the rooms no opening
  shows. Doors always count as open, so nothing pops in when one opens.
- **Characters and creatures:** their real models, clothing and palette swaps, and animation
  from their motion tables: idle, walk, run, turn, jump, combat stances, attacks, casting and
  emotes.
- **Held items:** weapons, bows, wands and shields are drawn in the hand, both in the world and
  in the character window.
- **Armor and clothing** lying around or on display have an inside, so they aren't see-through from their open side.
- **Effects and sound:** particle effects, sounds and ambient audio from the dats, plus portal space.
- **Your own music:** folders for the login screen, towns, wilderness, dungeons and combat (`/music`).

### Playing
- **Logging in:** a server browser fed from a public server list, or any address you type. Then
  character select, character creation (heritage, appearance, attributes, skills, starting town)
  and deletion (and restoring, while the server still keeps the character).
- **Movement:** client-side prediction and collision, kept in step with the server.
- **Combat:**
  - Melee, missile and magic stances, chosen from what you wield.
  - A power bar, attack height, targeting (with the original's Auto Target), and floating combat text.
- **Resting:** sit, crouch or lie down to recover faster.
- **Camera:** third person at any distance, or first person.
- **Magic:** a spellbook with filters, several spell bars that name the selected spell and show a wielded wand's own spell, a cast bar, and spell hover cards. A
  spell you don't want can be deleted from the book. Filters include recalls and Fellowship spells. Spell bars can be saved by name and loaded on another character. On the Tethana
  server its own level IX spells are there too, with no game file to patch and nothing changed for other servers.
- **Inventory:**
  - A paperdoll and all your packs shown as one bag, with Sort and Stack buttons, plus ground containers and giving items.
  - Double-click or Shift + right-click equips an item from your packs; right-click examines it, and
    hovering compares it with what you're wearing.
  - Vendors and trading with other players. A components drawer keeps the amounts you want and refills them at a vendor.
  - Salvaging, and tinkering with the chance shown before you apply.
- **Character:** attributes, skills and raises, titles, vassals, society rank and ratings. The experience bar goes
  on past level 275 on DreamWeave and on Infinite Leaftide's chart.
- **Housing and barber:** your house, its guests and upkeep, houses for sale, and a barber window with a live picture.
- **Social:**
  - Chat tabs and channels, tells and emotes.
  - A gesture wheel (hold G, point, let go; or tap G and click): the standard emotes, each acted
    out by a small copy of your own character.
  - Friends and squelch lists, and fellowships with a party frame.
  - Allegiance, with online indicators for your monarch, patron and vassals, the message of the day and officers.
    Passed-up experience shows in full on servers that send it.
  - The retail client's chat commands, typed with `@` or `/`: travel (`@lifestone`,
    `@marketplace`, `@house recall`, `@allegiance hometown`), `@age`, `@birth`, `@loc`, `@afk`,
    corpse consent and `@permit`, house and allegiance management, `@chat`, `@notell`,
    `@filter`, `@join`/`@leave`, `@log`, `@loadfile`, and the standard emotes (`*wave*`).
    `@help` lists the topics; any other `@command` goes to the server. Render, speaker and
    `@deaths` commands are left out.
- **Information:**
  - Item, creature and player examine windows.
  - A world map of the real land in 3D: at a slant, from above or turned freely, with a search. RynthNav's place
    list, when you have it, adds dungeons, portals, lifestones, vendors and people.
  - A rotating minimap with the LifeTank route drawn on it, and floor plans in dungeons.
  - A quest log and tracker, with contracts, timers and quests you haven't picked up yet.
  - Click a portal on the world map and the map moves to where it leads, or opens the dungeon it leads
    into. In the list, double-click or shift-click it; on a dungeon's plan, shift-click it.
  - A route plotter on the world map: draw a LifeTank or VirindiTank `.nav` route on a dungeon's floor
    plan without going there. It fills in the way round corners, pits and furniture and marks legs
    that can't be walked. Double-click or shift-click a dungeon on the map (M) or in its list, or use
    **Plot on map** on LifeTank's Nav page. **Go There** has RynthNav take you to the dungeon, and
    **Go, Then Walk It** has LifeTank walk the route once there. It draws dungeons only, and doesn't know of locked doors or monsters.

- **Bug reports**: `/bug what went wrong` saves a text file and a picture of the screen in
  `Documents\Virindi\Bug Reports` and opens that folder. Nothing is sent anywhere. The text leaves out
  your login, your Windows user name and what people said; the picture shows whatever is on the screen.

### The interface
- **Layout:** a modern MMO HUD (unit frames, target frame, buff bar, XP bar, micro menu, bag bar)
  with windows you can drag where you like (and lock there), and settings for the interface scale and the chat's text size.
- **Art:** drawn with ACUI's art, following the AC++ layout guides.
- **Character options:** the ones the server keeps with your character, on their own page in Options.
- **Keys:** every key can be rebound in Options, including chords such as Shift+Tab.
- **Accessibility:** large readable text, colour-coded vitals, hover help on almost everything,
  and alerts for low health.

---

## LifeTank

LifeTank is a port of the [LifeTankX](https://github.com/nestea2004/LifeTankX) macro, rewritten
in C# against Virindi's own game model instead of Decal. Open it with **K** or the micro menu.

It is built from **modules** that a small engine runs by priority, with one module in control
at a time:

| Module | What it does |
| --- | --- |
| **Combat** | Picks targets by your monster list. Switches to the right weapon, bow or wand, and says so when its combat type doesn't match what you hold. Fights in melee, with a bow (reloading from your pack) or with war or void magic: debuffs first, then bolts, arcs or rings. |
| **Buffs and vitals** | Keeps your buffs up at the best level you know. Buffs your buddies and heals your fellows. Heals, restores stamina and mana by spell, kit or potion, and uses mana stones. |
| **Loot and salvage** | Opens your kills' corpses and keeps what your filters, name lists and spell rules allow. Salvages what it looted and fletches arrows. Tracks rares and counts supplies. |
| **Navigation** | Records routes as you walk and plays them once, in a loop or back and forth. Handles portal and recall waypoints, opens doors, walks round walls, stays near a spot, and follows a player. With RynthNav it can travel to a place, then hunt there. |
| **Fellowship and options** | Chat commands (`/lt`), auto-fellowship with a waiting list, fellows' heal and buff requests, auto-replies to tells, stop conditions, and a draggable HUD with XP per hour. |

- **Profiles:** settings are saved per character, and named profiles can be copied between
  characters.
- **Commands:** type `/lt help` in chat for the command list, for example `/lt start`,
  `/lt stop`, `/lt pause` or `/lt rebuff`.
- **You stay in control:** your movement keys always take over from the macro at once. Anything
  that sends messages or logs you out is off until you turn it on.

Left out of the port on purpose: the licence check and updater, anti-detection code, IRC remote
control, Decal memory hooks, and uploads to outside websites.

---

## Where your metas, routes and loot profiles are

In `Documents\Virindi`, a folder for each kind:

| Folder | What is in it |
| --- | --- |
| `MetaFiles`, `NavProfiles`, `LootProfiles` | RynthAi's metas, routes and loot profiles |
| `VirindiTank` | the VirindiTank files LifeTank reads |
| `LifeTank\Routes`, `LifeTank\Profiles` | the routes and named profiles you save in LifeTank |

The first start copies your existing files there and deletes none: RynthAi's old folders are kept in
`%APPDATA%\Godot\app_userdata\Virindi\rynth\before-documents`, with links left in their old places, and
`C:\Turbine\Plugins-Dev\VirindiTank` is only copied from. To use another
folder, type it under "Profile folder" in Options: the next start copies your files there.

## VirindiTank files

LifeTank reads the files you already have from VirindiTank, read-only, from the folder you pick
(by default `Documents\Virindi\VirindiTank`):

| File | Where | What it does |
| --- | --- | --- |
| **Character profiles** (`.usd`) | Profiles page | Imports supported options, monster rules and healing kit names. Check the log for skipped entries. |
| **Routes** (`.nav`) | Nav tab, Route, "VTank routes" | Circular, linear, once and follow routes, with every waypoint kind: points, portals, recalls, pauses, chat lines, NPC talk, vendors, jumps and checkpoints. |
| **Metas** (`.met`) | Meta page | States and rules run as VTank runs them: all its conditions and actions, call/return, watchdogs, embedded routes and VTank options. |
| **Expressions** | in metas, `/ub mexec` | VTank's expression language with UtilityBelt's functions: variables (`$` memory, `@` per character, `&` per server), lists, dictionaries, world objects, actions, fellowship, quests, stopwatches and the game calendar. |
| **Loot profiles** (`.utl`) | Loot tab, "VTank profile" | VTClassic's rules, checked in order, decide what is kept, salvaged or sold; its salvage-combine ranges feed the salvager. Rules on colour read the armour groups from your VirindiTankClassicLooter folder. |

Typed `/vt` and `/ub` lines (for example `/vt opt set EnableNav true`, `/ub mexec setvar[x,1]`)
work in chat and from metas and routes. Every UtilityBelt function answers; `netclients[]` lists
the other Virindi clients on this PC, without their names or tags. Commands that write VirindiTank's
files (`/vt nav save` and the like) are skipped, as LifeTank keeps its own.

Press **K**, save your current LifeTank profile, then open **Profiles** and select a `.usd`
from your VTank folder. **Import** stops the macro. Review the monster list and settings
before restarting. Gear IDs, active routes, metas and loot profiles stay in place. In a
running meta, `/vt settings load Name` loads Name.usd from the Meta folder without stopping.
VTank distances use map units, so `/vt opt set AttackDistance 0.1` means 24 metres.
Enable OpenDoors to use nearby doors along the route. NavPriorityBoost puts travel ahead of normal combat.

Quest status returns 1 when ready. Use **Legacy quest status** for older LifeTank metas
that expected the reverse. Kill task progress uses the server quest counters.
Review unfamiliar metas before running them. Commands such as `/ub give` can transfer items
and `/ub prepclick yes 5` can accept the next yes/no prompt within five seconds.
`/ub autovendor` buys and sells by a UtilityBelt vendor profile.

---

## Mag-Tools

Mag-Tools' trackers and tools are built into the client, written against Virindi's model after
[Mag-Tools by Mag-nus](https://github.com/Mag-nus/Mag-Plugins). Open them with **J** or the
micro menu.

| Tab | What it does |
| --- | --- |
| **Combat** | Damage given and taken per monster, by element and by weapon or magic, with evades, resists, crits, kills and damage per second; this session or lifetime. |
| **Mana** | Each worn item's mana, burn rate and time left, with a warning before one runs out, and a small on-screen panel. |
| **Inventory**, **Corpses**, **Players** | Supplies used per hour and time until out, profit per hour, your corpses with their coordinates, and the players you have seen. An identified item prints Mag-Tools' one-line summary in chat. |
| **Chat** | A chat log per character per day with search (and import of Mag-Tools' logs), spam filters, and a frame-rate cap. |
| **Tools** | Mana recharging, buying and selling by a vendor's profile, trades, auto pack, a looter for what you open yourself, item search and tinkering helpers. |
| **Macros** | Commands at login and on a timer, log out on death, yes to crafts above a chance, idle chores and one-touch heal. |

The `/mt` commands work in chat, metas and routes: `/mt help` lists them (use, give, equip,
cast, face, jump, fellow, vendor, opt and more).

---

## Plugins

Virindi can load plugins written for [RynthCore](https://aelrynth.com/git/rynth/RynthCore), rebuilt for 64-bit.
Nothing is injected into anything: Virindi offers them the same interface, and RynthCore's own bar and panels.
The download includes them.

| Plugin | What it does |
| --- | --- |
| **RynthAi** | A second macro, with its own monster, item, route, meta and loot editors. It and LifeTank never control the character at the same time. |
| **RynthNav** | Travels to a place, dungeon, town or coordinates by walking, portals and recalls. Its map data comes from a RynthCore install. |
| **RynthChat**, **RynthTracker**, **RynthInventory** | Chat windows and filters, session tracking, and a search through all your characters' items. |
| **RynthOracle**, **RynthVision**, **RynthLua** | Quest flags and timers, marks drawn in the world, and Lua scripts. |
| **RynthNet**, **RynthSort**, **RynthDefective** | Links the clients on your computer, sorts your packs, and adds an item bar. |
| **Server plugins** | Made for particular servers, such as Coldeve, DreamWeave and Infinite Leaftide. Each loads only on its own server. |

Type `/plugins` in chat to see what is running. [RynthSuite plugins](docs/plugins.md) has the details and how to
build and add one. Plugins are programs, so only add ones you trust.

---

## Getting started

### What you need
- **Windows 10 or 11, 64-bit.** Other platforms Godot supports may work, but are untested.
- **The Asheron's Call dat files** (`client_portal.dat`, `client_cell_1.dat`,
  `client_highres.dat`, `client_local_English.dat`) from an end-of-retail install.
- **An ACE server** to play on, either your own or one from the server list.

### Download it

Get the zip from [Releases](https://github.com/nestea2004/Virindi/releases), unzip it anywhere and run
`Virindi.exe`. Then [log in](#log-in).

### Or build it from source

You also need **[Godot 4.7 .NET](https://godotengine.org/download)**, the edition with C# support, and the
**[.NET 10 SDK](https://dotnet.microsoft.com/download)**.

```powershell
git clone https://github.com/nestea2004/Virindi.git
cd Virindi
& '<path to>\Godot_v4.7.2-stable_mono_win64.exe' --path .\Virindi
```

Godot builds the C# on first launch. The plugins aren't part of the source: see
[RynthSuite plugins](docs/plugins.md).

### Log in

On the login screen:

1. Pick a server with **Browse servers…**, or type your server's address and port (9000 is
   ACE's default).
2. Enter your account and password. Tick **Remember password** to keep it: it is sealed by
   Windows (DPAPI) so only your Windows sign-in on this computer can open it, in
   `accounts.json` in Virindi's data folder. Without the tick, only the server, account and dat
   folder are remembered. Every account that logs in is added to **Saved accounts** at the top,
   to pick next time; **Forget** removes one and its password.
   To run several accounts side by side, give each its own shortcut:
   `Virindi.exe -- --account <name>` (or `<name>@<server>`) logs a saved account with a kept
   password straight in. Tick **Allow dual logging** first: with it off, Virindi won't log in
   while another Virindi is running. Either way, the same account can't be logged in on the
   same server twice.
3. Point **Asheron's Call folder** at the folder that holds your `.dat` files.

### The console client

`src/AcClient.Cli` is a small text client, useful for testing a server or the protocol. It
logs in, picks a character, enters the world and chats:

```powershell
dotnet run --project src/AcClient.Cli -- --host your.server.address --verbose
```

Its options are `--port` (default 9000), `--account`, `--character` and `--verbose` (a
packet-level log). It always asks for the password at a hidden prompt, never on the command line.

---

## Controls

These are the defaults; all of them can be changed in **Options → Keybindings** (F10).

| Key | Action | Key | Action |
| --- | --- | --- | --- |
| W / S, ↑ / ↓ | Run forward / back | ` | Combat mode |
| A / D, ← / → | Turn | Tab / Shift+Tab | Next / previous enemy |
| Q / E | Sidestep | Backspace | Nearest enemy |
| Shift (hold) | Walk | R | Use the selection |
| Space | Jump (hold to charge) | 1 – 0, Ctrl+-, Ctrl+= | Action bar |
| - / = | Previous / next NPC or enemy | F | Pick up the selection |
| Num Lock | Autorun | Ins / PgUp, Del / PgDn | Spell bar and spell |
| Both mouse buttons | Run forward | End | Cast the selected spell |
| Right-drag, wheel | Look around, zoom (all the way in: first person) | Enter | Chat (`/t name, message` for tells) |
| I | Inventory | Ctrl+R | Reply to the last tell |
| P | Paperdoll | C | Character sheet |
| B | Spellbook | M | Map |
| O | Friends and social | L | Quest log |
| K | LifeTank | J | Mag-Tools |
| G | Gesture wheel (hold or tap) | H | My House |
| Esc | Menu | Ctrl+F | Show the frame rate |
| T | Examine the selection | Home | Select your last attacker |
| Y | Previous selection | U | Select yourself |
| `,` / N / `.` | Sit / crouch / lie down | Numpad . / 0 | First person / camera behind you |
| Numpad 4 / 6 / 8 / 2 (hold) | Swing the camera left / right / up / down | Numpad + / - (hold) | Zoom out / in (Options can swap them) |
| F12 | Screenshot | F3 | Show collision shapes |

---

## Project layout

```
Virindi/                 the Godot project (C#)
  Scripts/World/         terrain, cells, models, animation, collision, the player and camera
  Scripts/Ui/            login, character select and creation, HUD, windows, LifeTank pages
  Scripts/Automation/    LifeTank's bridge to the client (driver, steering)
  Scripts/Audio, Effects sound and particle effects
  Assets/acui/           ACUI art and fonts (see their own licences)
src/AcClient.Core/       the engine-free core: no Godot references, so it can be unit tested
  Net/, Crypto/          AC's reliable-UDP session, checksums, ISAAC
  Messages/              opcodes, message parsers and builders
  Session/GameClient     the game-level flow and the events the UI listens to
  Dat/                   dat file reading: models, cells, landscape, motion, spells, sounds, ...
  World/                 the game model: objects, inventory, combat, spells, social, quests
  Automation/            LifeTank: the engine and its modules
src/AcClient.Cli/        the console client
tests/AcClient.Core.Tests/  the unit tests, including loopback tests against a fake ACE server
```

The split matters. Everything about the protocol, the dats and the game's rules lives in
`AcClient.Core`, which knows nothing about Godot. The Godot project only draws and handles input.
That keeps most of the client testable without a window, a server or a GPU.

---

## Development

### Build and test

```powershell
cd Virindi; dotnet build            # the Godot project
dotnet test tests/AcClient.Core.Tests
```

Tests that read the dat files look for them in the folder named by the `VIRINDI_AC_FOLDER`
environment variable, or else in a usual install folder. When no dats are found, those tests
pass without checking anything, so the suite still runs without the game installed.

### Tethana's spells

`src/AcClient.Core/Servers/tethana-spells.tsv` is the list of Tethana's own spells, taken from its
[NinthCircle](https://github.com/nestea2004/NinthCircle) mod. After spells are added there, run
`python tools/tethana-spells.py` (`--check` only says whether the list is in step, `--branch` names a
branch that isn't merged yet), then build. Virindi adds them in memory where the server calls itself Tethana.

### Offline previews

Most windows have a preview that runs without a server, which is handy for working on the
interface. Pass the flag after `--`:

```powershell
& '<godot>' --path .\Virindi -- --character-preview
```

| Flag | Shows |
| --- | --- |
| `--hud-preview`, `--frames-preview` | The HUD and unit frames |
| `--character-preview [--page Skills] [--on-server Tethana]` | The character sheet, with that server's own spells |
| `--inventory-preview` | Paperdoll, packs and quick bar |
| `--inspect-preview` | Item, creature and player examine windows |
| `--combat-preview` | Spell bars, cast bar and power bar |
| `--social-preview`, `--quests-preview` | Community windows and the quest log |
| `--housing-preview`, `--barber-preview` | The housing and barber windows |
| `--options-preview` | Options and keybindings |
| `--lifetank-preview [Page] [--reload]` | The LifeTank window |
| `--map-preview --map-only --map-plot 0002` | The route plotter on a dungeon, with a route clicked in |
| `--map-preview --map-only --map-mouse --shot out.png` | The world map, with drags, clicks and double-clicks tried on it; results are printed |
| `--magtools-preview [Page]` | The Mag-Tools window |
| `--login-preview`, `--servers-preview`, `--charselect-preview`, `--chargen-preview` | The screens before the world |
| `--landscape A9B4`, `--dungeon 0002` | A landblock or a dungeon. Add `--full-scenery` to compare distant vegetation and rocks without the size cutoff. |
| `--login-check 01300113 --login-seconds 190` | Offline world with 300 objects plus the player. Use a scratch APPDATA folder since the test loads plugins and saves settings. Check `user://session-performance.log` for FPS, memory and draw counts. |
| `--model 02000001 [--mtable 09000001 --motion 44000007]` | A model with an animation |
| `--effects`, `--portal-preview`, `--collision` | Particle effects, portal space and collision |

They also render to images for checking a change, using Godot's movie writer:
`--write-movie out.png --fixed-fps 10 --quit-after 15`. Most also take `--shot out.png`, which saves one picture and quits.

---

## Protocol notes

- Login goes to the base port (9000), and the ConnectResponse must go to base port + 1. Everything
  else goes to the base port.
- Packets that carry messages use encrypted checksums (header hash + (payload hash XOR the next
  ISAAC key)). Acks and NAKs use plain checksums and reuse the current sequence number.
- The DAT check is answered with an empty iteration list, which ACE takes as "up to date".
- A new arrival stays in portal space until the client sends the `LoginComplete` game action.
- Wielded items come as a CreateObject whose Parent flag gives the holder and location. ParentEvent
  (0xF749) and PickupEvent (0xF74A) move them between hand and pack, and the Setup's holding
  locations say which part of the body holds them.

The protocol and game rules were checked against the
[ACEmulator source](https://github.com/ACEmulator/ACE). No ACE code is included.

---

## Credits and licences

- **ACUI interface art** by [gvbz](https://github.com/gvbz/ACUI), MIT licensed and used with the
  owner's permission (`Virindi/Assets/acui/LICENSE.txt`).
- **Quattrocento** font, SIL Open Font License 1.1 (`Virindi/Assets/acui/fonts/OFL.txt`).
- **Game pictures** in `Virindi/Assets/acui/game/`, and the Virindi Inquisitor's Mask app icon in
  `Virindi/Assets/icon/` (icon 0x0600226A, cleaned up and enlarged), are taken from Asheron's
  Call's own files and are not covered by the MIT licence.
- **Plugin interface** after [RynthCore](https://aelrynth.com/git/rynth/RynthCore) by Tom Bohar, MIT licensed
  (`src/AcClient.Core/Plugins/Rynth/LICENSE-RynthCore.txt`), and so are its **bar and panels** (`src/RynthUi`), drawn with
  [Dear ImGui](https://github.com/ocornut/imgui) through [ImGui.NET](https://github.com/ImGuiNET/ImGui.NET) (both MIT), with
  Phosphor icons (MIT) and the Barlow font (OFL). See [RynthSuite plugins](docs/plugins.md).
- **Quest list** in `Virindi/Assets/quests/quests.csv` (the quest log's Available tab and quest
  names) is the curated master list of [Oracle of Dereth](https://github.com/advis61/OracleOfDereth)
  by Advis Eveldan, MIT licensed (`Virindi/Assets/quests/LICENSE-OracleOfDereth.txt`).
- **LifeTank** is a C# port of [LifeTankX](https://github.com/nestea2004/LifeTankX).
- **Mag-Tools** features follow [Mag-Tools by Mag-nus](https://github.com/Mag-nus/Mag-Plugins)
  (LGPL 2.1). Virindi's versions are written anew against its own model; no Mag-Tools code is
  included.
- **VirindiTank**, **VTClassic** and **UtilityBelt** file formats and the meta expression
  language are read so your existing routes, metas and loot profiles keep working; none of their
  code is included.
- **[ACEmulator](https://github.com/ACEmulator/ACE)**, whose work makes playing Asheron's Call
  possible today.
- **Asheron's Call** belongs to its rights holders (Turbine, now Warner Bros. Games). Virindi
  includes none of the game's dat files: you bring your own.
