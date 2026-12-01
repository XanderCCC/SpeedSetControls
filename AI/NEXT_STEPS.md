# Next steps (30 Nov 2026)

Project: SpeedSetControls, folder `D:\Speed Set\Class375\AI\SpeedSetControls`. GitHub: XanderCCC/SpeedSetControls. Board: Trello "Class 375 Cab Desk".

## Do these now

1. **Delete the old `CabDesk` folder** (with its bin and obj) if it is still there. The project was renamed to SpeedSetControls.
2. **Build and test.** In PowerShell:

   ```
   cd "D:\Speed Set\Class375\AI\SpeedSetControls"
   dotnet build
   dotnet test tests\SpeedSetControls.Core.Tests
   ```

   301 tests expected. The newest code (Settings window, calibration, power button, safe shutdown, desk separate from the sim) built and ran on the PC on 30 Nov. Paste any error or oddity to Claude.
3. **Try the app:** `dotnet run --project src\SpeedSetControls.App`.
   - Leave *Test sim* and *Emulator* selected and press the red power button. It turns green and the emulator windows appear (the desk is on; the sim is not connected yet). Then press *Connect sim*: the lamps and needles follow the test sim.
   - Open **Settings** and look at each tab. Try the dial light boxes (the manual box is greyed out while the sim is in charge), the lamp brightness fader, and Restore defaults.
   - Press the green power button: lamps go off, needles ease to zero, the desk closes (the sim stays connected). Tick *Close the app after a safe shutdown* to see it close too.
4. **Against a real sim:** Classic (RailDriver + Emulator) or TSW (start TSW with `-HTTPAPI`, sit in a Class 375 cab). Moving emulator controls should move the cab.

## When the real hardware exists

- Plug in the panels, set *Panels* to *USB panels*. Watch the self-test (lamps held 2 s, blink, slow gauge sweeps) and the health dots on the Test page (Developer mode).
- **Settings > Calibration:** learn the nine handle notches (E, B3, B2, B1, Off, P1 to P4), then set each gauge's zero and full-scale position using the Test page sliders.
- Check which lamps actually dim (brake gauge light is on/off only).
- Standalone PBC idea (handle as a USB game controller): firmware side, Grok's.

## Still open

- Controls with no sim control found yet: line and MCB lamps, fault acknowledge, TPWS and TSO lamps, safety isolated, sand, DRA, hazard and wash, and a TSW instrument-light control for the dial lights (TSW uses the master key for now).
- Blue door interlock lamp: drive from the sim (`HandleDoorInterlock`, unverified) or derive on the PC.
- Does TSW enforce Brake hold only below 3 mph (Brad says the real train does)?
- Reload the mapping when the TSW train changes mid-session.
- Speed set is removed from the PC app (1 Dec): 375s originally had it but it was later removed. The firmware still reports `SPEEDSET_SW` and `SPEEDSET_BTN` until Grok drops them; the app just logs and ignores them.
- Brake dial: the real face has m.r. 0 to 10 bar on the left and b.c. 0 to 7 bar on the right, so the b.c. mapping is now 7 bar = full travel. Make sure the physical b.c. face is printed that way.
- Emulator: compare the plates with the real 375 cab (photos or the "375 Cab for SIM" doc) and tune colours and shapes. Dial lights, DRA, safety systems isolated, hazard and wash are now placed; the dials have printed scales that glow when the dial light is on.
- Questions for Brad are in `QUESTIONS_FOR_COUSIN.md`.

## For release (after the hardware works)

- A publish profile for a single self-contained `SpeedSetControls.exe` and an installer, keeping the config and mapping files next to the exe.

## What is already built

- Serial protocol v1 and `panels.json` (single source of truth for every control). Firmware by Grok is in `firmware/`.
- Connection manager (panels found by their ID, never by COM port), panel emulator laid out like the real plates, simulated plug and unplug.
- Sim layer: test sim, RailDriver (Classic) and TSW HTTP API, with per-train mappings for the 375/3 and 375/9.
- Mapping with curves, door chords (Door Release held with All or SDO Release for about a second), dial lights, lamp brightness.
- Main window with the power button, auto-connect, Developer mode, self-test, test page with health checks.
- Settings window with tabs: General, Simulator, Panels and lights, Calibration, Logs (`SpeedSetControls\docs\SETTINGS.md`).
