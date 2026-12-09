<img src="SpeedSetControls/src/SpeedSetControls.App/Assets/logo.png" alt="Speed Set Sims logo" width="120" align="right">

# Speed Set Controls

A home-built **Class 375 Electrostar cab desk**: three Arduino Pro Micro panels (LEFT, CENTRE, RIGHT) talking over USB to a Windows app that drives **Train Simulator Classic** (RailDriver) and **Train Sim World** (HTTP API).

| Folder | What it is |
|---|---|
| `SpeedSetControls/` | The Windows app (C#, .NET 8, WPF, x64). Start with `SpeedSetControls/README.md`. |
| `SpeedSetControls/docs/` | `PROTOCOL.md` (the serial protocol the firmware speaks), `MAPPING.md` (panel to sim mapping), `SETTINGS.md` (Settings window and power button). |
| `firmware/` | Arduino firmware for the three panels, written against `PROTOCOL.md` v1. See `firmware/README.md` and `firmware/MISMATCHES.md`. |
| `AI/` | Hand-over notes between the PC-app side and the firmware side, and the user's checklist (`NEXT_STEPS.md`). |

## Where things stand

- **PC app:** working against both simulators with the built-in panel emulator. Panel emulator, test page, self-test, calibration, settings, power button and safe shutdown are all in. Real panels now work on the bench (buttons, lamps and the handle pot), and the app can flash their firmware (developer mode: Settings > Firmware).
- **Firmware:** written, matching the control names in `panels.json`. Bench-tested on a real board; released as `.hex` files on the GitHub releases page.
- **Next:** build the desk, then calibrate the handle notches and gauge end stops from the Settings window. The open items list is in `AI/NEXT_STEPS.md`.

## Build and run (Windows, .NET 8 SDK)

```
cd SpeedSetControls
dotnet build
dotnet test tests\SpeedSetControls.Core.Tests
dotnet run --project src\SpeedSetControls.App
```

Project board: Trello, "Class 375 Cab Desk".

## Quick scripts (Windows)

Double-click these in the `tools` folder:

- `update-and-run.bat` pulls, builds, runs the tests, then starts the app.
- `run.bat` builds and starts the app (no pull, no tests).
- `publish-exe.bat` pulls and makes a standalone `SpeedSetControls.exe` in a `publish` folder.
