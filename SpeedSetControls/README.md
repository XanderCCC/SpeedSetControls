<img src="src/SpeedSetControls.App/Assets/logo.png" alt="Speed Set Sims logo" width="120" align="right">

# Speed Set Controls

Windows app (C# / .NET 8 / WPF, x64) that sits between a home-built Class 375 Electrostar cab desk (three Arduino Pro Micro panels) and the train sims: **Train Simulator Classic** through the RailDriver DLL, and **Train Sim World** through its HTTP API.

```
 Arduino LEFT ─┐                                   ┌─ Test sim (fake, moves gauges and lamps)
 Arduino CENTRE ┼─ USB serial ─ Connection ─ Mapper ─┼─ RailDriver (raildriver64.dll)      Train Simulator Classic
 Arduino RIGHT ─┘     (PROTOCOL.md)  manager        └─ TSW HTTP API                      Train Sim World
        ▲
        └── or the on-screen Panel Emulator, which speaks the same protocol
```

## What the app does

- **Power button** (top left) is the **desk**: red = off, press to start it (opens the panels, runs the self-test); green = on, press for a **safe shutdown** (lamps off, needles eased to zero, then the panels close, optionally closing the app). It never touches the sim.
- **Connect sim** is separate from the desk: it connects automatically once pressed, and reconnects if the sim drops. Nothing starts at launch unless you turn on *Start the desk when the app starts* and/or *Connect to the sim when the app starts*. The log says when a panel goes offline.
- **Panel emulator** that looks like the real panels and speaks the real protocol, so everything runs without hardware. You can unplug and replug emulated panels to test the health checks.
- **Panel self-test** when USB panels connect: lamps held on, blinked, then slow gauge sweeps.
- **Test page** with a health dot per panel, sliders for every lamp and gauge, and live inputs.
- **Settings window** (tabs: General, Simulator, Panels and lights, Calibration, Logs): sim connection details and mapping choice, panel timeout, door hold time, dial lights (follow the sim or manual), lamp brightness, handle notch learning, gauge end stops, startup options, log folder. See `docs/SETTINGS.md`.
- **Developer mode** (a tick box in Settings > General): live values, log, controller dump, full TSW dump (every endpoint, no filtering, slow, writes `tsw-full-dump.txt`), change recording (with a No filter option that includes audio and meters but never the clock), test page, self-test, debug window.
- **Realism** (Settings > Realism, off by default): the main reservoir and brake cylinder needles move with weight, with separate apply and release speeds.
- **Train changes in TSW**: if every mapped control stops answering (new train, or you left the cab) the app disconnects and, with Connect automatically on, reconnects and picks the mapping that suits the new train.
- **Per-train mappings for TSW**, picked automatically from the controllers the loaded train offers: Class 375/3 and 375/9.

## Status

| Part | State |
|---|---|
| Serial protocol and spec | Done: `docs/PROTOCOL.md`, `src/SpeedSetControls.Core/Protocol/` |
| Control catalogue (every control, one JSON file) | Done: `Definitions/panels.json` |
| Connection manager (panels found by their ID, not COM port) | Done, tested with the emulator |
| Panel emulator | Done |
| Sim layer: test, RailDriver and TSW backends | Done, run against both real sims |
| Mapping (JSON, curves, chords for the doors) | Done: `config/sim-mapping*.json`, `docs/MAPPING.md` |
| Settings, calibration, power button, safe shutdown, desk separate from the sim | Builds and runs on the PC (30 Nov); calibration needs the real hardware |
| Real panels | Not built yet; handle and gauge calibration wait for them |

Code written in the most recent sessions was not compiled where it was written (no .NET SDK there), so the first step on a new change is always: build, run the tests, tell Claude about any error.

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

**Trying it against a sim:** start the sim and load a Class 375 (scenario or free roam), run the app, pick the simulator, press the red power button to start the desk, then *Connect sim*. For Train Simulator Classic the app needs `raildriver64.dll` from the game's `RailWorks\plugins` folder; set its location in Settings > Simulator if it is not found. For Train Sim World, turn on the HTTP API (the `-HTTPAPI` launch option) and the app reads the key from Documents\My Games. Pick *Test sim* to see it work with no game running.

**Panels.** The *Panels* box chooses what plays the desk: *None* (sim only), *Emulator* (three clickable panels on screen) or *USB panels* (scans the serial ports every few seconds and identifies each panel by its `ID` reply). After connecting, each panel's switch positions are sent to the sim, so the desk is the authority.

**Developer mode** (Settings > General): *Record changes* logs every change to a cab control while you operate it in the sim; *Dump controllers* writes every controller with its range and value to a text file beside the exe.

## Open items

See `../AI/NEXT_STEPS.md` and the Trello board for the live list. The main ones: handle notch and gauge end-stop calibration (need the real hardware), unconfirmed sim controls for some lamps and buttons, and the door and brake-hold behaviour to confirm with the real driver.
