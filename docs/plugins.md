# RynthSuite plugins

Virindi can run plugins written for [RynthCore](https://aelrynth.com/git/rynth/RynthCore). RynthCore
itself works inside the original 32-bit client, so it can't run here; Virindi offers plugins the same
interface instead (`src/AcClient.Core/Plugins/Rynth`).

This is the first stage. What works:

- loading plugins, their start, turn each frame, login and logout
- chat: reading it, writing to it, hiding lines, plugin commands
- reading the game: the player, objects and their properties, packs, spells known and in effect, selection

Not offered yet, and plugins are told so: moving, fighting, casting, using and moving items, trading,
and drawing windows. RynthChat is the only plugin tried so far. RynthAi is refused: it reads the
original client's memory at fixed addresses, which would crash Virindi.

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
