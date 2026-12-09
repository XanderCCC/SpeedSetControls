<img src="src/SpeedSetControls.App/Assets/logo.png" alt="Speed Set Sims logo" width="120" align="right">

# Speed Set Controls

A home-built **Class 375 Electrostar cab desk**: four Arduino Pro Micro units (panels LEFT, CENTRE, RIGHT and the driving controls unit PBC) talking over USB to a Windows app (C# / .NET 8 / WPF, x64) that drives **Train Simulator Classic** (RailDriver DLL) and **Train Sim World** (HTTP API).

```
 Arduino LEFT ─┐                                   ┌─ Test sim (fake, moves gauges and lamps)
 Arduino CENTRE ┼─ USB serial ─ Connection ─ Mapper ─┼─ RailDriver (raildriver64.dll)      Train Simulator Classic
 Arduino RIGHT ─┘     (PROTOCOL.md)  manager        └─ TSW HTTP API                      Train Sim World
        ▲
        └── or the on-screen Panel Emulator, which speaks the same protocol
```

| Folder | What it is |
|---|---|
| `src/`, `tests/`, `config/` | The Windows app, its tests, and the sim mapping files. |
| `docs/` | `PROTOCOL.md` (the serial protocol the firmware speaks), `MAPPING.md` (panel to sim mapping), `SETTINGS.md` (Settings window and power button). |
| `firmware/` | Arduino firmware for the panels, written against `PROTOCOL.md` v1. See `firmware/README.md` and `firmware/MISMATCHES.md`. |
| `tools/` | Windows scripts to update, build, run and publish. |

## Where things stand

- **PC app:** working against both simulators with the built-in panel emulator. Panel emulator, test page, self-test, calibration, settings, power button and safe shutdown are all in. Real panels now work on the bench (buttons, lamps and the handle pot), and the app can flash their firmware (Settings > Firmware).
- **Firmware:** written, matching the control names in `panels.json`. Bench-tested on a real board; released as `.hex` files on the GitHub releases page.
- **Next:** build the desk, then calibrate the handle notches and gauge end stops from the Settings window. The live to-do list is on the Trello board "Class 375 Cab Desk".

## What the app does

- **Power button** (top left) is the **desk**: red = off, press to start it (opens the panels, runs the self-test); green = on, press for a **safe shutdown** (lamps off, needles eased to zero, then the panels close, optionally closing the app). It never touches the sim.
- **The sim** is found and connected by itself when the app opens (Automatic spots whether Train Simulator Classic or Train Sim World is running), and reconnects if it drops or the train changes. **Connect sim** is only there to disconnect it (and connect again). The log says when a panel goes offline.
- **Tray icon** by the clock: a speedometer for the desk with a corner dot for the sim, green or red, with a right-click menu.
- **Panel emulator** (engineer tool) that looks like the real panels and speaks the real protocol, so everything runs without hardware.
- **Panel self-test** when USB panels connect: lamps held on, a lamp sweep, then slow gauge sweeps.
- **Settings window** (General, Simulator, Panels and lights, Calibration, Realism, Logs, Firmware): sim connection and mapping choice, door hold time, dial lights, lamp brightness, handle notch learning, gauge end stops, startup options, realism options, log folder. See `docs/SETTINGS.md`.
- **Developer mode** (a tick box in Settings > General): live values, log, test page, self-test. An **engineer code** unlocks the deepest tools (controller and TSW dumps, change recording, debug window, panel emulator and plug simulation, test sim, firmware Advanced options). See `docs/SETTINGS.md`.
- **Train changes in TSW:** if every mapped control stops answering (new train, or you left the cab) the app disconnects, reconnects and picks the mapping that suits the new train. Mappings are per train family (375, 378, 387) and picked automatically.

## Layout

```
SpeedSetControls.sln
Directory.Build.props            net8.0, nullable on, C# 12
docs/PROTOCOL.md                 wire protocol: firmware is written against this
docs/MAPPING.md                  mapping format, calibration, dial lights, confirmed behaviour
docs/SETTINGS.md                 Settings window and the power button
config/sim-mapping.json          Classic: panel control to sim controller links and curves
config/sim-mapping-tsw*.json     Train Sim World, one per train family (375/3, 375/9)
src/SpeedSetControls.Core/       no UI; everything testable
  Protocol/                      messages, parser, formatter, constants
  Definitions/                   panels.json and the PanelCatalogue loader
  Sim/                           ISimBackend, TestSimBackend; RailDriver/ and Tsw/ backends
  Connection/                    transports (serial, in-memory), ModuleLink, ConnectionManager, PanelSelfTest, PortFilter
  Emulation/                     EmulatedModule: a software panel that speaks the real protocol
  Mapping/                       Curve, MappingConfig, SimMapper, SimBridge (polls the sim, applies calibration)
  Settings/                      AppSettings (settings.json beside the exe)
  Logging/                       FileLogger
src/SpeedSetControls.App/        WPF shell (x64): main window, emulator, test page, settings, debug window
tests/SpeedSetControls.Core.Tests/   xUnit; TestData/ holds the Class 375 controller dump
```

## Design decisions

- **The emulator is a virtual module.** It will implement the same transport interface as a real serial port and speak the real protocol, so the connection manager, mapper and debug window run the same code with or without hardware.
- **One control catalogue.** `panels.json` lists every control with its module, kind and range. The protocol doc tables, the emulator layout and the mapping config validation all come from it.
- **Firmware stays dumb.** It debounces and reports raw values (handle = raw 0..1023) and moves gauges to per-mille positions. Calibration, notch logic and unit scaling live on the PC, so changes don't need reflashing.
- **Modules are identified by their `ID` reply, not by COM port**, so USB socket order doesn't matter.
- **Sim backends sit behind one interface** (named controllers in, named controllers out), so RailDriver and the TSW HTTP API are interchangeable.

## Build and test

Needs the .NET 8 SDK. The App project needs Windows; Core and the tests build anywhere.

```
dotnet build
dotnet test tests/SpeedSetControls.Core.Tests
dotnet run --project src/SpeedSetControls.App
```

**Trying it against a sim:** start the sim and load a Class 375, run the app; the desk turns on and the sim is found and connected by itself. For Train Simulator Classic the app needs `raildriver64.dll` from the game's `RailWorks\plugins` folder; set its location in Settings > Simulator if it is not found. For Train Sim World, turn on the HTTP API (the `-HTTPAPI` launch option); the app reads the key from Documents\My Games. In Developer mode, pick *Test sim* to see it work with no game running.

## Quick scripts (Windows)

Double-click these in the `tools` folder:

- `update-and-run.bat` pulls, builds, runs the tests, then starts the app.
- `run.bat` builds and starts the app (no pull, no tests).
- `publish-exe.bat` pulls and makes a standalone `SpeedSetControls.exe` in a `publish` folder.

## Releases

App releases are tagged `app-vX.Y.Z` (for example `app-v0.1.0-beta.1`); pushing such a tag builds, tests and publishes the Windows zip. Firmware releases are tagged `fw-vX.Y.Z` and carry one `.hex` per panel (`LEFT-0.2.0.hex`, with `bench` in the name for bench builds); the app's Settings > Firmware tab lists them.

Project board: Trello, "Class 375 Cab Desk".
