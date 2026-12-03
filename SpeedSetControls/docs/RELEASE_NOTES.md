# SpeedSetControls 0.1.0 beta 1

First beta of the Class 375 Electrostar cab desk app. Windows 10 or 11, 64-bit. No .NET install needed.

**Install:** unzip the whole folder anywhere and run `SpeedSetControls.exe`. Keep the folder together: the sim mapping files
(`sim-mapping*.json`) sit beside the exe. Settings and logs are saved beside it too.

**Status:** beta. No real panels have been connected yet. Everything has been tried with the built-in panel emulator against the
real sims. Expect rough edges and please send recordings and logs.

## What is in it

**The desk**
- Three Arduino Pro Micro panels (LEFT, CENTRE, RIGHT) over USB serial, using the line-based protocol v1 in `docs/PROTOCOL.md`.
- A full panel emulator window (the same protocol over an in-memory link) for working with no hardware.
- Power button with safe shutdown, panel self-test, test page and module health dots (Developer mode).
- Settings window: connection, calibration (handle notch learning, gauge end stops), dial and lamp brightness, Realism, developer options.

**The sims**
- **Train Simulator Classic** (Armstrong Powerhouse 375) through the RailDriver DLL.
- **Train Sim World** (Class 375 packs) through its HTTP API, mapping picked automatically for the train. If the train changes, the
  app disconnects and reconnects by itself.
- Mapping files are plain JSON (`docs/MAPPING.md`); every panel control is either mapped or explained in an `unmapped` list.

**Tools**
- Recorder (Developer mode): writes `changes-*.txt` and a twice-a-second `series-*.csv` of pressures, speed, brakes, doors and lamps.
- Full dump of the sim's controllers, and a built-in test sim that behaves like a small train.

**Realism options (Settings > Realism, all off by default)**
- Brake gauge needle weight (apply and release times).
- Brake hold limit: Brake hold only works at low speed (3 mph default, as Brad says for the real 375).
- Simulated main reservoir for sims that report none: starts charged at 7.5 bar, compressor cuts in at 7.2 and out at 7.8.
- Speedo waver and junction jitter, kept gentle.
- A hidden anti-ice Easter egg: ten quick presses make every lamp and needle dance for 6 seconds.

## What changed in the run-up to this beta (2 to 3 December)

- **Classic mapping from three recordings:** main reservoir needle matches the cab (7.5 bar); DRA lamp follows the sim; Line lamp
  always on; safety systems isolated lamp follows the DVD isolation; right-hand door cluster and SDO releases mapped.
- **Doors:** the blue interlock lamps and the doors-open lamps are worked out from the door sounds; each door release cluster opens only
  its own side (driver's side = left, second man's = right).
- **Train fault lamp:** lights for 1.35 s when the reverser comes out of OFF (start-up and self-test); Fault Acknowledge puts it out early.
- **Speedo waver:** made much gentler and slower.
- **Disconnecting the sim** eases needles and lamps down to zero over 1.5 s instead of snapping off.
- **Test sim** is now a small realistic train; the recorder gained the series file.
- Full list with commit numbers: `CHANGELOG.md` in this zip.

## Known limits

- No real panels yet: handle notch learning, gauge end stops and all firmware behaviour are untried on hardware.
- Train Sim World: door mapping, DRA lamp readback, interlock and safety lamps are unproven; brake hold limit unconfirmed in TSW.
- Door Close buttons close both sides.
- Not mapped (no sim signal found yet): MCB/ADD lamp, TPWS and TSO lamps, sand, hazard and wash buttons, TSW instrument lights.
- Anti-ice button and lamp need the firmware input and output (Grok).

## Still to come

- First real run on the desk: Stage 1 bench test (one CENTRE module), then half and full desk.
- TSW: full dump of the cab to map the missing lamps, blue interlock and safety lamps; confirm brake hold behaviour.
- Train fault lamp as a status indicator for connection and module problems (PC link lost needs firmware help).
- Minimise to the system tray with status icons (dash = speedometer, sim = socket and plug, green or red) and a right-click menu.
- Per-side Door Close, if wanted.
- Standalone USB game-controller mode for the power/brake handle (firmware side first).
- Single-exe installer.
- Later, not started: desk profiles for other cabs (377, 387), and a Class 700 power/brake controller desk.
