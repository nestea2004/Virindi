# AcGodot

A clean, readable Asheron's Call client for ACE servers, heading for a Godot front end.

## Layout

| Project | What it is |
| --- | --- |
| `src/AcClient.Core` | Engine-free library: networking, protocol, game state. No Godot references, so it can be unit-tested and reused. |
| `src/AcClient.Cli` | Console client: log in, pick a character, enter the world, chat. Milestone 1. |
| `tests/AcClient.Core.Tests` | Unit tests plus a loopback test that runs a full login against a fake ACE server. |

Inside the core:

- `Crypto/` — `Hash32` (packet checksum) and `Isaac` (checksum key stream).
- `Net/` — wire format: `PacketHeader`, `Packet`, `Fragment`, reader/writer, and `NetSession`, the reliable-UDP session (handshake, sequencing, acks, retransmits, fragment reassembly).
- `Messages/` — opcodes, `GameMessage`, parsers for server messages, builders for client messages.
- `Session/GameClient` — the game-level flow and the events a UI subscribes to.

## Running

```powershell
dotnet run --project src/AcClient.Cli -- --host tethana.tycel.me --verbose
```

Options: `--port` (default 9000), `--account`, `--character`, `--verbose` (packet-level log).
The password is always read from a hidden prompt, never from the command line.

In world: type to talk, `/t Name, message` to send a tell, `@command` goes to the server, `/quit` to leave.

## Protocol notes

- Login goes to the base port (9000); the ConnectResponse must go to base port + 1 (9001). Everything else goes to 9000.
- Packets carrying messages use encrypted checksums (`header hash + (payload hash XOR next ISAAC key)`); acks and NAKs use plain ones and reuse the current sequence number.
- The DAT check is answered with an empty iteration list, which ACE treats as "up to date".
- The server keeps a new arrival in portal space until the client sends the `LoginComplete` game action.

Protocol details were checked against the ACEmulator source (github.com/ACEmulator/ACE); no ACE code is included.

## Virindi (the Godot client)

Run it (builds the C# automatically):

    & '<path to>\Godot_v4.7.2-stable_mono_win64.exe' --path .\Virindi

| Control | Action |
|---|---|
| W/S or Up/Down | Run forward / back (hold Shift to walk) |
| A/D or Left/Right | Turn |
| Q/E | Sidestep |
| Space | Jump |
| Both mouse buttons | Run forward |
| Right-drag / scroll | Look around / zoom |
| Left-click | Target (creatures show health) |
| Enter | Chat (`/t name, message` for tells) |
| ` | Combat mode (shows the action bar) |
| Esc | Menu |

Development views (after `--`, no login needed): `--model 02000001 [--mtable 09000001 --motion 44000007]`,
`--landscape A9B4`, `--dungeon 0002`.

What is drawn from the dats: textured terrain (AC's per-cell triangle split), buildings and fixed
objects, building interiors and dungeons (EnvCells), procedural scenery (trees, bushes, rocks),
and objects with their real models, clothing/palette swaps and idle/walk/run animation.
