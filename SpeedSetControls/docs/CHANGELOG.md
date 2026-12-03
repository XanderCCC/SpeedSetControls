# Change summary, 2 to 3 December 2026

Everything here is built and pushed but only tested with the emulator and the test sim (no compiler in the authoring
session, no real panels yet). First job on the PC: `dotnet build`, then `dotnet test tests\SpeedSetControls.Core.Tests`
(expect 335 passing).

## Realism (Settings > Realism, all off by default)

- **Brake hold limit** (78a08e8): Brake hold only works below a set speed (default 3 mph, Brad; the Armstrong model allows about 6).
- **Simulated main reservoir** (78a08e8, cbae507, 48f1517): for sims that report none. Starts charged at 7.5 bar (Brad), compressor
  cuts in at 7.2 and out at 7.8, air used when the brake cylinder rises, slow leak. Ignored when the sim reports a real one.
- **Speedo waver and junction jitter** (78a08e8, then d3bf1a9 made it much gentler): about 0.2 mph waver, kicks under 1 mph every 8 to 25 s.
- **Anti-ice Easter egg** (78a08e8, 18acfbf, 9b017fe): ten quick presses in 5 s make every lamp and needle dance for 6 s, then the
  sim values return. Emulator anti-ice is a single yellow button that lights (2eaaa76). Tick box name to be changed later (user).

## Train Simulator Classic mapping (from the three recordings)

- Main reservoir needle follows `MyMainAirPressure` (f90d3a0), the same as the cab needle and Brad's 7.5 bar.
- **DRA lamp** follows the sim's own DRA state, plunger as fallback (9dc31f6, 48f1517).
- **Blue interlock lamps** worked out from the door sounds, since `DoorInterlockLight` never moves (48f1517).
- **Right-hand door cluster, SDO releases, safety systems isolated lamp** (follows `DVDIsolate`), and the **Line lamp always on** (52caf08).
- **Each door release cluster opens only its own side** (8c3aa44): driver's side = left doors, second man's = right doors. Door Close still closes both sides.
- **Doors-open lamp per side** from the door sounds (016bed5, 00cbf22).
- **Train fault lamp** (312334f to f697845): app-made, lights for 1.35 s when the reverser comes out of OFF
  (the start-up and self-test state). Fault Acknowledge puts it out early. Off at all other times.

## Desk behaviour

- **Disconnecting the sim** eases needles and lamps down to zero over 1.5 s instead of snapping off (6165d61).

## Test sim and recorder

- The test sim is now a small train: key, reverser and handle drive speed, brake cylinder, reservoir, doors, brake hold and lamps
  (e6e498e, 2135351).
- Recorder writes a twice-a-second `series-*.csv` as well as `changes-*.txt` (2a499e0, 7b2ca53).

## Notes and findings

- `AI/AP375_RECORDING_20261202.md`, `AI/AP375_MANUAL_NOTES.md`: what the Classic recordings and the Armstrong manual show.
- Ideas logged in `AI/NEXT_STEPS.md` and on Trello, not started: train fault lamp as a connection/module status indicator (PC link
  lost needs firmware; module offline is PC side), and minimise to tray with a speedometer (dash) and socket-and-plug (sim)
  green/red status icons and a right-click menu.

## Still open

- TSW: DRA lamp readback, blue interlock and safety lamps, brake hold limit, door mapping unchanged. Needs the full TSW dump.
- Door Close per side (user not yet asked).
- Waiting on others: Grok's CENTRE bench build and anti-ice firmware pins; Stage 1 bench test.
