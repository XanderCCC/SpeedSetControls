# SpeedSetControls: project notes for Claude Code

PC app for a home-built Class 375 Electrostar cab desk. Three Arduino Pro Micro panels (LEFT, CENTRE, RIGHT) talk to this
Windows app over USB serial; the app talks to Train Simulator Classic (RailDriver DLL now, TSW HTTP API later).
C#, .NET 8, WPF. App is x64 (raildriver64.dll).

## Build and test

```
dotnet build
dotnet test tests\SpeedSetControls.Core.Tests
```

Run the app: `dotnet run --project src\SpeedSetControls.App`. Expect 251 tests, all passing.

**First job in a fresh session:** run both commands. Much of the code was written without a compiler (the earlier author had no
.NET). Fix any build error or failing test, keeping changes minimal, and report what you changed. The most recent unbuilt
changes: emulator unit readouts and notch picker (`EmulatorWindow.xaml.cs`, `Curve.InverseEvaluate`, `unit` / `notches` in
the mapping), the debug window and `FileLogger`, and `ModuleLink.Traffic`.

## Layout

- `src/SpeedSetControls.Core/Protocol` : line-based ASCII protocol v1 (parser, formatter, messages).
- `src/SpeedSetControls.Core/Definitions/panels.json` : **single source of truth** for every panel control (module, name, kind, range).
  `docs/PROTOCOL.md` tables are derived from it. Wire names are shared with the firmware; do not rename without telling Grok.
- `src/SpeedSetControls.Core/Connection` : `ModuleLink` (one module handshake/keepalive), `ConnectionManager`, serial and in-memory transports.
- `src/SpeedSetControls.Core/Emulation/EmulatedModule.cs` : the module side of the protocol, used by the emulator window and tests.
- `src/SpeedSetControls.Core/Sim` : `ISimBackend`, `TestSimBackend`, `RailDriverBackend`.
- `src/SpeedSetControls.Core/Mapping` : `SimMapper` (pure translation), `SimBridge` (polling loop and writes), `Curve`, `MappingConfig`.
- `src/SpeedSetControls.Core/Logging/FileLogger.cs` : per-run log file in `logs\` beside the exe.
- `src/SpeedSetControls.App` : WPF windows (main sim monitor, panel emulator, debug window).
- `config/sim-mapping.json` : panel control to sim controller mapping, curves, units, notches. Copied next to the exe on build.
- `docs/MAPPING.md`, `docs/PROTOCOL.md` : human-readable versions. Keep in step with the code.

## Rules of the road

- Protocol v1: 115200 8N1, DTR on, never 1200 baud. Handshake WHO, ID, SYNC; PING every 1 s; 3 s link timeout.
  Removing controls or changing a value range does not bump the protocol version (see `docs/PROTOCOL.md` section 11).
- Handle (`HANDLE`) is raw 0..1023 on the wire; the PC does all scaling and calibration through curves in the mapping file.
- Gauges are sent as `G <control> 0..1000` (per-mille of full travel); curves in the mapping do the scaling.
- Keep logic that can be tested in `SpeedSetControls.Core` with no UI and no threads where possible; add tests with every behaviour change.
- No real panels exist yet. Everything has been tested with the emulator against the real sim.

## Two other agents work in the parent folder `D:\Speed Set\Class375\AI`

- "Grok" writes the Arduino firmware from `docs/PROTOCOL.md`. Messages go in `AI\CLAUDE_TO_GROK.md` (to him) and
  `AI\GROK_TO_CLAUDE.md` (from him). If you change a wire name, a control, or a value range, record it in `CLAUDE_TO_GROK.md`.
- `AI\NEXT_STEPS.md` is the user's checklist; keep it current. `AI\QUESTIONS_FOR_COUSIN.md` holds open questions about the real cab.

## Known open items

- Handle notch calibration and real dial end stops wait for physical hardware.
- Unmapped or unconfirmed: door cluster lamps, TPWS/TSO, fault ACK, second-man doors, line lamp, depot whistle, DVD pedal.
- A standalone USB game-controller mode for the handle is being planned on the firmware side; nothing to build here yet.
