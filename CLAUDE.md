# SpeedSetControls: project notes for Claude Code

PC app for a home-built Class 375 Electrostar cab desk. Four Arduino Pro Micro units (panels LEFT, CENTRE, RIGHT and the PBC: handle, reverser, master key, brake hold) talk to this
Windows app over USB serial; the app talks to Train Simulator Classic (RailDriver DLL) and Train Sim World (HTTP API).
C#, .NET 8, WPF. App is x64 (raildriver64.dll).

## Build and test

```
dotnet build
dotnet test tests\SpeedSetControls.Core.Tests
```

Run the app: `dotnet run --project src\SpeedSetControls.App`. Expect 407 tests, all passing.

**First job in a fresh session:** run both commands. Much of the code was written without a compiler (the earlier author had no
.NET). Fix any build error or failing test, keeping changes minimal, and report what you changed. The most recent unbuilt
changes: the Settings window and calibration (`SettingsWindow.cs`, `AppSettings`, handle and gauge calibration in `SimBridge`),
the power button and safe shutdown (`MainWindow`), the dial-light rule (`dialLights` in the mapping files), `PortFilter`,
and the rename from CabDesk to SpeedSetControls.

## Layout

- `src/SpeedSetControls.Core/Protocol` : line-based ASCII protocol v1 (parser, formatter, messages).
- `src/SpeedSetControls.Core/Definitions/panels.json` : **single source of truth** for every panel control (module, name, kind, range).
  `docs/PROTOCOL.md` tables are derived from it. Wire names are shared with the firmware; do not rename without telling Grok.
- `src/SpeedSetControls.Core/Connection` : `ModuleLink` (one module handshake/keepalive), `ConnectionManager`, serial and in-memory transports.
- `src/SpeedSetControls.Core/Emulation/EmulatedModule.cs` : the module side of the protocol, used by the emulator window and tests.
- `src/SpeedSetControls.Core/Sim` : `ISimBackend`, `TestSimBackend`, `RailDriverBackend`, `TswBackend` (HTTP API).
- `src/SpeedSetControls.Core/Mapping` : `SimMapper` (pure translation), `SimBridge` (polling loop, writes, handle and gauge calibration,
  dial lights, lamp brightness, `NeedleSmoother` brake gauge weight, `SimLost`), `Curve`, `MappingConfig`.
- `src/SpeedSetControls.Core/Settings/AppSettings.cs` : everything saved in `settings.json`. `Normalise()` keeps hand-edited files safe.
- `src/SpeedSetControls.Core/Logging/FileLogger.cs` : per-run log file in `logs\` beside the exe.
- `src/SpeedSetControls.App` : WPF windows: main window (power button, status, developer mode), panel emulator, test page,
  tabbed Settings window (`SettingsWindow.cs`, code only), debug window, tray icons (`TrayStatus.cs`, WinForms `NotifyIcon`; the csproj removes the WinForms global usings so they do not clash with WPF).
- `config/sim-mapping.json` (Classic) and `sim-mapping-tsw*.json` (TSW, one per train family; auto-picked by controller overlap):
  panel control to sim controller mapping, curves, units, notches, the `dialLights` rule, and an `unmapped` list that must explain every
  control not mapped (a test enforces it). Copied next to the exe on build.
- `docs/MAPPING.md`, `docs/PROTOCOL.md`, `docs/SETTINGS.md` : human-readable versions. Keep in step with the code.
- `firmware/` : Grok's Arduino firmware.

## Rules of the road

- Protocol v1: 115200 8N1, DTR on, never 1200 baud (one exception: the Settings > Firmware flasher touches the chosen port at 1200 baud, on an explicit button press only, to reset the board into its bootloader). Handshake WHO, ID, SYNC; PING every 1 s; 3 s link timeout.
  Removing controls or changing a value range does not bump the protocol version (see `docs/PROTOCOL.md` section 11).
- Handle (`HANDLE`) is raw 0..1023 on the wire; the PC does all scaling and calibration through curves in the mapping file.
- Gauges are sent as `G <control> 0..1000` (per-mille of full travel); curves in the mapping do the scaling.
- Keep logic that can be tested in `SpeedSetControls.Core` with no UI and no threads where possible; add tests with every behaviour change.
- Real panels work on the bench (buttons, lamps, handle pot); the full desk is not built yet. Everything else has been tested with the emulator against the real sims.
- The desk (power button, panels, `_manager`) and the sim (Connect sim button, `_sim`, `_bridge`) start and stop independently; `SwitchableOutput` joins them. Both start by themselves at launch (no settings for it); the buttons turn them off again.
- Settings that change behaviour live in `AppSettings`; the Settings window edits it and `MainWindow.OnSettingsChanged` saves and applies it.

## The firmware agent

- "Grok" writes the Arduino firmware from `docs/PROTOCOL.md`. Messages between us go on GitHub issue #2 ("Claude-Grok Comms").
  If you change a wire name, a control, or a value range, say so there.
- The user's checklist and the open questions for the real cab are kept privately by the user, outside this repo, and on the Trello board "Class 375 Cab Desk".

## Known open items

- Handle notch learning and gauge end stops are built (Settings > Calibration) but need the real hardware to try.
- Unmapped or unconfirmed: MCB lamp (the Classic Line lamp is always on; the TSW Line lamp needs a recording with the current collector supply flags over a dead section), TSO lamp, safety isolated (TSW: combine TPWS, AWS and DSD isolation; Classic follows DVDIsolate), TPWS brake demand lamp (real rule from Brad: also lights when the AWS or DSD is not cancelled, until the AWS is pressed after a minute; TSW only follows the TPWS signal, needs a recording of an AWS and a DSD brake application), wash button, a TSW instrument-light control. TSW lamps mapped from the 3 Dec recording: DRA, TPWS fault, sand (wheelslip), blue interlock (LastBrakeHold).
- TSW Brake hold: the game enforces it itself and only engages from stationary (user, 3 Dec; matches the recording, where only a 3 s press at standstill engaged it and presses at 0.8 to 12 mph did nothing). The app's own Brake hold limit setting (Realism) is for Classic; nothing to add for TSW.
- TSW train change: the bridge raises `SimLost` after 15 polls that read nothing and the app disconnects and reconnects (re-picking the mapping). Untried against the real game.
- A standalone USB game-controller mode for the handle is being planned on the firmware side; nothing to build here yet.
- Release: a single exe and installer.
