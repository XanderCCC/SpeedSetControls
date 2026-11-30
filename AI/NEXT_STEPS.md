# Next steps (30 Nov 2026)

## Do these now, in this order

1. **Build and test.** In PowerShell:

   ```
   cd "D:\Speed Set\Class375\AI\SpeedSetControls"
   dotnet build
   dotnet test tests\SpeedSetControls.Core.Tests
   ```

   The connection manager and emulator were written without a compiler, and so were this evening's smaller changes (toggle buttons, Record changes). Expect around 200 tests. If anything fails, paste the error text to Claude or save it in this folder.

2. **Emulator with no game.** `dotnet run --project src\SpeedSetControls.App`, leave *Test sim* selected, set *Panels* to *Emulator*, press *Connect*. Three panel windows appear. The table should show moving sim values, and the emulated gauge bars and lamps should follow them. Clicking a button, flipping a switch or moving the handle should show up in the log.

3. **Emulator against the game.** Load the Class 375 in Train Simulator Classic, pick *RailDriver* and *Emulator*, press *Connect*. Moving controls in the emulator should move them in the cab, and the gauge and lamp displays should follow the sim. Connecting sends the emulator's resting positions to the sim (reverser OFF, handle in the middle, DRA off), which is what the real desk will do too.

4. **Real panels** once Grok's firmware is flashed: set *Panels* to *USB panels*.

## Whenever you are at the desk

- Watch the **line lamp** in the cab. `LineLight` read 0 while the train was powered, so the mapping may be wrong or inverted.
- Try the **depot whistle** and the **second-man door controls** with *Record changes* on.
- Questions for your cousin are in `QUESTIONS_FOR_COUSIN.md`.

## Done this session

- Build, tests (202 passing) and the emulator against the game: working. All emulator controls drive the sim, including AWS reset (now mapped to `MyAWSReset`).
- Gauge curves set from the sim's dial faces: speedo 0-120 mph, m.r. and b.c. 0-10 bar.

## Written 30 Nov, needs build and test

- Emulator unit readouts (mph / bar) and a nine-notch handle picker. New optional `unit` and `notches` fields in `config\sim-mapping.json`.
- Debug window (button in the main window) and file logging: every protocol line (TX/RX, including PING/PONG), sim writes and app messages go to `logs\speedsetcontrols-<date>.log` beside the exe. The newest 20 files are kept.
- Run `dotnet build` then `dotnet test tests\SpeedSetControls.Core.Tests` (255 expected; the new app-settings tests are included), then try the emulator and the Debug window.

## Door clusters (30 Nov, needs build and test)

- The desk now has three red buttons (Door Release, All Release, SDO Release), a doors-open lamp and a blue close/interlock button per door cluster (driver and second man), renamed in `panels.json`. SDO is unmapped until the TSW backend exists. Grok has been told to match the firmware (see `CLAUDE_TO_GROK.md`).
- Door Release must be held with All Release (or SDO Release) for 1 second before the sim sees a release (`chord` in `config\sim-mapping.json`, rule explained in `docs\MAPPING.md`).
- In the emulator, Ctrl+click a button to make it stay pressed so you can hold two at once.
- Second-man doors and most door lamps have no sim controller yet.

## TSW backend (30 Nov, needs build and test)

- New backend **TSW (HTTP API)** in the backend dropdown, with its own mapping file `config\sim-mapping-tsw.json`.
- It was written from the published API description and has never run against the game. To try it: start TSW with the launch option `-HTTPAPI`, sit in the cab, choose it, Connect, then Dump controllers. Send me `tsw-controllers-dump.txt` (beside the exe) and I will fill the TSW mapping in, including SDO release.
- Pictures: the door and cab pictures are in Google Drive and I cannot open them. Download them into `D:\Speed Set\Class375\Pictures` and I can lay the emulator out like the real plates.

## Not done yet

- No real hardware exists yet. Handle notch calibration and confirming the real dial end stops wait for the physical desk.
- Grok's pin-map Google doc was being updated for the notch LEDs and the third gauge; check it when convenient.
- Second-man doors, line lamp and depot whistle still need testing with *Record changes* on.

## For release (user's idea, 30 Nov)
- A proper **Settings page**: simulator and panels defaults, connect automatically, panel self-test, TSW key file and address, RailDriver DLL path, which train mapping to use (auto or pick one), log folder, start with Windows.
- **One "Developer mode" tick box** in it that turns on everything for engineers: engineer tools (live values, log, dump, record), test page, debug window, simulate plugging panels, run self-test. Off by default, so a normal user only sees the status card, Connect, and Settings.
- Needs: move the existing engineer toggle and plug simulator under that box, add the settings fields to `AppSettings`, a publish profile for a single `.exe` and an installer.


## Renamed and Settings (30 Nov, later)

- The project is now **SpeedSetControls**. Use the new folder `D:\Speed Set\Class375\AI\SpeedSetControls`. Delete the old `CabDesk` folder (including its bin and obj) so nothing stale is built. The exe is `SpeedSetControls.exe`.
- Connect automatically, Panel self-test, Dial lights (follow the sim, or a manual switch, plus a brightness fader), Lamp brightness and Engineer tools now live in the **Settings** window (button in the main window).
- Dial lights: "Controlled by the sim" (Classic: InstrumentLights on the touch screen; TSW: master key) or a manual on/off box that is greyed out while the sim is in charge.
