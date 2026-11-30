# Speed Set Controls

Windows app (C# / .NET 8 / WPF) that sits between a home-built Class 375 Electrostar cab desk (three Arduino Pro Micro panels) and Train Simulator Classic. TSW support comes later as another backend.

```
 Arduino LEFT ─┐                                   ┌─ Test sim (fake, moves gauges/lamps)
 Arduino CENTRE ┼─ USB serial ─ Connection ─ Mapper ─┼─ RailDriver (raildriver64.dll)   [stub, to fill in]
 Arduino RIGHT ─┘     (PROTOCOL.md)  manager        └─ TSW HTTP API                     [later]
        ▲
        └── or the on-screen Panel Emulator, which speaks the same protocol
```

## Status

| # | Part | State |
|---|---|---|
| 1 | Serial protocol + spec | **Done** – `docs/PROTOCOL.md`, `src/SpeedSetControls.Core/Protocol/` |
| – | Control catalogue (every control, one JSON file) | **Done** – `Definitions/panels.json` |
| 2 | Connection manager (auto-detect modules by ID) | **Written, untested** – `src/SpeedSetControls.Core/Connection/` |
| 3 | Panel emulator window | **Written, untested** – `Emulation/EmulatedModule.cs`, `EmulatorWindow` |
| 4 | Debug window + file logging | Planned |
| 5 | Sim layer: test backend + RailDriver backend | **Written, untested** – `src/SpeedSetControls.Core/Sim/` |
| 6 | Mapping config (JSON) with value scaling | **Written, untested** – `config/sim-mapping.json`, `docs/MAPPING.md` |

Steps 1, 5 and 6 build and pass on your PC, and the RailDriver backend has been run against Train Simulator Classic. Steps 2 and 3 were written without a .NET SDK, so they have not been compiled or run: build, run the tests, then try *Panels: Emulator* in the app.

## Layout

```
SpeedSetControls.sln
Directory.Build.props            net8.0, nullable on, C# 12
docs/PROTOCOL.md                 wire protocol – firmware is written against this
docs/MAPPING.md                  mapping format, calibration, controls still to check
config/sim-mapping.json          panel control <-> sim controller links and scaling curves
src/SpeedSetControls.Core/                no UI; everything testable
  Protocol/                      messages, parser, formatter, constants
  Definitions/                   panels.json + PanelCatalogue loader
  Sim/                           ISimBackend, TestSimBackend
  Sim/RailDriver/                raildriver64.dll wrapper + RailDriverBackend
  Connection/                    IModuleTransport (serial + in-memory), ModuleLink (handshake, PING, timeouts), ConnectionManager
  Emulation/                     EmulatedModule: a software panel that speaks the real protocol
  Mapping/                       Curve, MappingConfig, SimMapper, SimBridge (polls the sim ~20 Hz)
src/SpeedSetControls.App/                 WPF shell (x64): sim monitor window + panel emulator window
tests/SpeedSetControls.Core.Tests/        xUnit; TestData/ holds the Class 375 controller dump
```

Still to come in Core: `Logging/` (debug window and log file).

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

**Trying it against the sim:** start Train Simulator Classic and load the Class 375 (scenario or free roam), run the app, pick *RailDriver*, press *Connect*. The table shows each mapped sim value and the gauge/lamp value it becomes. *Dump controllers* writes every controller with its min, max and current value to the log and to `controllers-dump.txt` beside the exe. Pick *Test sim* to see it work with no game running. The app needs `raildriver64.dll` from the game's `RailWorks\plugins` folder; set its location in `settings.railDriverDllPath` if it isn't found.

**Panels.** The *Panels* box in the app chooses what plays the desk: *None* (sim only), *Emulator* (three clickable panels on screen, speaking the real protocol over an in-memory cable) or *USB panels* (scans the serial ports every few seconds and identifies each panel by its `ID` reply). With panels connected, each panel's current switch positions are sent to the sim straight after connecting, so the desk is the authority: the emulator starts with the reverser OFF, the handle mid-travel (notch 0), speed set OFF and every switch off.

**Record changes** (in the app) logs every change to a cab control while you operate it in the sim, to the log and to a `changes-<date>-<time>.txt` file beside the exe.

## Open questions

1. Check the guesses listed under "Assumptions" in `docs/PROTOCOL.md` against your real wiring (door buttons, TPWS controls, horn/wiper positions).
