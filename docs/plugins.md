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

Not offered yet, and plugins are told so: moving, fighting, casting, using and moving items, and
trading. RynthChat, RynthTracker and RynthInventory are the plugins tried so far. RynthAi is refused: it reads the
original client's memory at fixed addresses, which would crash Virindi.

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

## RynthInventory

`/ginv` opens its window: every character's items, searched by name, spell or rating. It knows a
character once you have entered the world with it here, and a chest or hook once you have opened it.

Built with [rynthsuite-virindi.patch](rynthsuite-virindi.patch) (run `git apply` in RynthSuite first),
it keeps its files in Virindi's data folder, under `rynth/plugins`, apart from the ones it keeps for
RynthCore. Built without it, it shares RynthCore's files in `%APPDATA%\RynthCore`.

## Adding one

Plugins are programs and can do anything on your computer that you can, so only add ones you trust.

Each goes in a folder of its own beside `Virindi.exe`, with the DLLs it was built with:
`plugins/RynthChat/RynthCore.Plugin.RynthChat.dll`. They load when you enter the world. Type
`/plugins` in chat to see which are running, and why any isn't.

The DLLs released for the original client are 32-bit and won't load. With RynthCore and RynthSuite
cloned side by side, build a 64-bit one from the RynthSuite folder:

```powershell
dotnet build Plugins\RynthCore.Plugin.RynthChat -c Release -p:PublishAot=false -p:PlatformTarget=x64 -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:SelfContained=false --output out\RynthChat
```
