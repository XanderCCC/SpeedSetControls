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

See `AI/AP375_MANUAL_NOTES.md` for what the Armstrong 375 manual says (keys, lamp behaviour, cold start, 6.5 bar main reservoir).

See `AI/ASSUMED_ANSWERS.md` for the open Brad questions the user asked me to settle by assumption on 2 Dec.

## Stage 1 bench test (Thursday 3 Dec evening)

- Needs Grok's bench build of CENTRE (buttons direct to pins, no 74HC165) and speed set dropped; note written 2 Dec in `AI/CLAUDE_TO_GROK.md`.
- On the PC: Settings > Panels > USB panels with only CENTRE plugged in. LEFT and RIGHT show offline, which is expected.
- Check: CENTRE `ID` and health dot, each button on the Test page, each lamp slider lights its LED, the pot moves HANDLE.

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

## Later projects (backburner, 1 Dec)

- **One app for different cabs and hardware.** A "desk profile" file per desk type (375, 377, 387, a standalone Class 700 power/brake controller) holding the modules and controls, the handle notch layout, the emulator plates, which gauges get brake-weight realism, and which trains and mapping files it works with. Staged path: (1) move the 375 into a profile with no behaviour change, (2) move the notch layout and the control names the code uses into it, (3) emulator plates from the profile, (4) a profile picker in Settings with calibration stored per profile, (5) add the other desks. Do it after the 375 desk has run on real hardware.
- **Variant differences to remember.** Speed set: 375s originally had it and it was removed, 377s have it (so it must be per profile; it was removed from the 375 profile on 1 Dec, commit d684105). 387: dual voltage (AC pantograph and DC shoe), so AC/DC system select, aux on/off, overhead circuit breaker and a pantograph monitoring light; also SPAD, overspeed AWS, brake release, manual suppression, DAS and a hill start button on the cab (Flickr caption); top speed 110 mph so the speedometer face may differ. Brake hold limit differs by source: Armstrong pack 377/387 models up to 6 mph, Brad says 3 mph on the real 375.
- **Anti-ice button (built 2 Dec, not yet run on the PC).** Brad: every 375 has one, it does nothing in the real cab or the sim, and hold about 2 seconds switches the yellow lamp on, hold again switches it off. `ANTI_ICE_BTN` and `LAMP_ANTI_ICE` are in `panels.json` (CENTRE); the PC times the hold in `SimBridge`; the emulator plate under the brake gauge works. Firmware (Grok) still needs the input and an output for the lamp, see `AI/CLAUDE_TO_GROK.md`.
- **Anti-ice Easter egg (idea, 2 Dec).** Once the anti-ice button is on the desk (Brad says every 375 has one; no sim function, the lamp just lights), pressing it a few times in a row makes the whole dashboard go berserk for a moment: needles sweep and flick, lamps flash. A joke, "probably realistic anyway". Needs: a press counter in the PC app, a short scripted sequence on the gauges and lamps, then back to the sim values. Off by default or behind a Settings tick box, user's call. **Built 2 Dec:** Settings > Realism > Extras tick box (off by default); ten quick anti-ice presses within 5 s run a 6 s dance (running lights, checkerboard, sparkle; needles wave, swing and flick; every lamp and needle on the desk, mapped or not) on every gauge and lamp, then the sim values return. Needs trying on the real desk.
- **Train fault lamp as a status indicator (idea, 3 Dec, user).** Besides its real job (it flashes 1.35 s when the reverser comes out of OFF), the train fault lamp could show a negative status on the dashboard, for example sim lost, a panel offline, or a mapping problem. Scope (user, 3 Dec): mainly connection-to-PC problems and module problems. Two halves: (1) **PC link lost**: the PC cannot send anything then, so CENTRE's firmware would have to light the lamp itself when its link times out (3 s, no PING), a Grok job; (2) **a module offline or faulty** (LEFT or RIGHT missing, handshake failed, link dropping): the PC lights `LAMP_FAULT_ACK` on CENTRE, steady or slow flash. Needs a pattern that is not confused with the real 1.35 s flash, and a rule for when it clears. Not started.
- **Minimise to the tray, with a small status widget (idea, 3 Dec, user).** An option to minimise the app to a system tray icon instead of the taskbar, and a small tray widget (click the icon for a popup) showing at a glance: panels connected (LEFT, CENTRE, RIGHT), sim connected, the current train, and quick buttons (connect or disconnect sim, power). The icon colour could follow status (green, amber, red), matching the fault-lamp status idea above. Confirmed by the user's screenshots (3 Dec): the Windows tray overflow icons, with a right-click menu like other apps have (Show App, status lines such as panels and sim connected, Connect or Disconnect sim, Power, Exit). Not started.
  - Tray status icons (user, 3 Dec): **dash** = a speedometer icon, green when the panels are connected and healthy, red when not; **sim** = a socket and plug icon, plugged in and green when connected, unplugged and red when disconnected. Two small icons, or one icon with both states in its menu and tooltip.
- **Class 700 power/brake controller** as its own small desk, reusing the protocol, handle calibration, Settings, logging and emulator.

## Simulated main reservoir (built 2 Dec, first version)

Built as `MainReservoirModel`: starts already charged at 7.5 bar (Brad, 2 Dec: the main res pipe should read 7.5 bar), compressor cuts out at 7.8 bar and back in at 7.2 bar, brake cylinder use and a slow leak draw it down; Settings > Realism tick box; ignored if the sim reports a real m.r. Placeholder numbers: replace with the Classic recording and Brad's figures. Original idea notes follow.

The TSW 375 gives no main reservoir value (Simulation_MR stays at 1), so the m.r. needle sits at rest there. Plan: a small PC-side model, used only when the mapping has no m.r. reading, with a Realism tick box (off by default). Compressor cuts in and out, brake applications draw it down, it builds from low at start-up and bleeds off with the key out. Numbers come from three sources, in this order of trust: real-world info from Brad, then a recording of the Armstrong Powerhouse add-on in Classic (which does supply `MyMainReservoirPressure`), then my placeholders. Cross-check by driving the model from a TSW recording's brake cylinder values and seeing that it looks plausible.

**Recording to take in Classic (Developer mode):**
1. Tick *No filter* (the normal filter hides `My...` controllers), then press *Record changes*. It now also samples every pressure, speed, brake, power and compressor-looking controller twice a second into `series-*.csv` (whatever the filter), and writes the starting values of everything into the changes file, so a long run can be plotted.
2. Start cold with the master key out, then key in and leave it a few minutes, through at least two compressor cycles.
3. Brake applications with a pause between: a light one, a few steps, a full service application.
4. Key out and leave it a minute to see it bleed off.
5. Stop and send both `changes-*.txt` and `series-*.csv` (both beside the exe; they include `MyMainReservoirPressure` and `MyBrakeCylinderPressure`, time-stamped). Say roughly when you did each thing (key in, brake steps) so it can be matched to the numbers. Note down anything on screen that looks like a compressor cut-in or cut-out.

**Questions for Brad:** the working pressure range (compressor cut-in and cut-out), how long the build-up takes from cold, roughly how far the m.r. dips on a heavy brake application, and whether it bleeds off with the key out.


- **Also built 2 Dec (Realism tab, all off by default):** Brake hold speed limit (default 3 mph, adjustable), speedo waver and junction jitter (`SpeedoWaver`). Both need a feel test on the real desk.
