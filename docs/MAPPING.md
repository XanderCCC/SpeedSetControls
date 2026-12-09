# Sim mapping

`config/sim-mapping.json` links every panel control (the names in `panels.json`) to a Train Simulator Classic controller name for the Armstrong Powerhouse Class 375, and says how values are scaled in between. Nothing here needs a rebuild of the code: edit the JSON, press **Reload mapping** in the app, connect.

The file is copied next to the exe when you build. Edit the one in `config\` and rebuild, or edit the copy beside the exe and press Reload mapping (it will be overwritten by the next build).

## File format

```json
{
  "settings": { "pollHz": 20, "railDriverDllPath": "" },
  "mappings": [
    { "control": "MASTER_KEY",   "controller": "MasterKey" },
    { "control": "GAUGE_SPEEDO", "controller": "MySpeedometerMPH",
      "curve": [[0, 0], [100, 1000]], "check": true, "note": "dial tops out at 100 mph" }
  ],
  "unmapped": [ { "control": "WASH_BTN", "note": "not in the sim" } ]
}
```

| Field | Meaning |
|---|---|
| `settings.pollHz` | How often sim values are read and pushed to the panels (1–100, default 20). |
| `settings.railDriverDllPath` | Full path to `raildriver64.dll`, or the folder containing it. Empty = search the usual places. |
| `mappings[].control` | Panel control name from `panels.json`. Whether it is an input (panel → sim) or output (sim → panel) comes from that file. |
| `mappings[].controller` | Sim controller name exactly as RailDriver reports it (case-sensitive). |
| `mappings[].curve` | Optional scaling, see below. |
| `mappings[].check` | `true` = this mapping or its scaling is a guess; listed in the app log on connect. |
| `mappings[].note` | Free text for you. |
| `mappings[].toggle` | `true` on a Button: each press flips a latching sim control between 0 and 1; the release is ignored. |
| `mappings[].chord` | `{ "with": "OTHER_BUTTON", "holdMs": 1000 }` on a Button: the sim only gets the press once both buttons have been held together for `holdMs` (default 1000), and the release as soon as either is let go. See "Door release rule". |
| `mappings[].unit`, `mappings[].notches` | Emulator only: a display unit for a gauge (`mph`, `bar`), and named detents for the handle's notch picker. |
| `unmapped[]` | Panel controls deliberately left without a sim controller, with the reason. A test fails if a control is neither mapped nor listed here, so nothing gets forgotten. |

An **input** may appear in several entries (one panel button can drive several sim controllers). An **output** (gauge or lamp) may appear only once.

## Scaling with `curve`

A curve is a list of `[from, to]` points. Values between points are interpolated in a straight line; beyond the first or last point the value is held flat. The `from` values must increase. Direction follows the control:

- **Inputs** (panel → sim): `from` is the panel value, `to` is what is written to the sim.
- **Outputs** (sim → panel): `from` is the sim value, `to` is the panel value (gauge 0..1000, LED 0..255).

| Want | Curve |
|---|---|
| Straight line, 0–100 mph over the full dial | `[[0, 0], [100, 1000]]` |
| Dial that isn't linear (more room at low speed) | `[[0, 0], [20, 250], [60, 600], [100, 1000]]` |
| Handle raw 0..1023 → sim -1..+1 | `[[0, -1], [1023, 1]]` |
| Invert a lamp | `[[0, 255], [1, 0]]` |
| Dim a lamp to half | `[[0, 0], [1, 128]]` |
| Switch positions to sim values | `[[0, 0], [1, 1], [2, 1]]` |

With **no curve**: an input is passed through unchanged; a LED turns fully on at a sim value of 0.5 or above and off below it (right for 0/1 lamps); a gauge value is passed straight through, so always give gauges a curve.

### Calibrating a gauge

Gauge positions are per-mille of the needle's full sweep (0 = zero stop, 1000 = full scale), and the firmware converts that to motor steps. For an X27.168 with a 315° sweep, a dial mark at angle *a* degrees from the zero stop is `1000 × a / 315`. For example 100 mph at 270° is `[100, 857]`.

1. Connect to the sim and use **Dump controllers** to see the controller's real min and max.
2. Write down the angle of a few dial marks (0, 20, 40 … top) and convert them with the formula.
3. Enter them as `[simValue, permille]` points, reload, and check the needle against the sim. Add points wherever it drifts.

## RailDriver notes

- The DLL is in the game's `RailWorks\plugins` folder. This app is 64-bit, so it needs **`raildriver64.dll`** (the 64-bit game is `RailWorks64.exe`); the 32-bit `raildriver.dll` will not load.
- Controllers appear only once a loco is loaded (scenario or free roam). Connecting earlier says so and can simply be retried.
- A controller's id is its position in the list; the app looks ids up by name at connect, so the order changing between locos does not matter.
- The Class 375 lists `HandBrake` twice; the first one is used.
- The backend uses the standard RailDriver calls: `SetRailDriverConnected(bool)`, `GetControllerList()` (names separated by `::`), `GetControllerValue(id, type)` with type 0 = current, 1 = min, 2 = max, and `SetControllerValue(id, value)`. If something reads wrong, those constants are at the top of `RailDriverBackend.cs`.

## Panel controls with no sim controller

None of these has a matching name in the Class 375 dump.

| Panel control | Description | Note |
|---|---|---|
| `TSO` | Train stop override | No Train Stop Override controller in the dump. |
| `LAMP_TPWS_BRAKE` | TPWS brake demand | No TPWS lamp controllers in the dump. |
| `LAMP_TPWS_FAULT` | TPWS fault | No TPWS lamp controllers in the dump. |
| `LAMP_MCB_VCB` | MCB/VCB lamp | Only AUD_VCB (audio) in the dump; no MCB/VCB lamp. Real rule (user, 2 Dec): lit when the MCB is disconnected and there is no power on the line. |
| `DS_DOOR_RELEASE` | Door release (driver) | Enable button of the release rule; no sim control of its own. |
| `LAMP_DS_DOORS_OPEN` | Doors open lamp (driver) | No controller in the dump; the app lights it per side from the door sounds (left = driver, right = second man). |
| `DS_SDO_RELEASE`, `SM_SDO_RELEASE` | SDO release buttons | Selective door opening exists only in TSW. |
| `SM_DOOR_RELEASE`, `SM_ALL_RELEASE`, `SM_DOOR_CLOSE` | Second-man door buttons | Untested in the sim. `DoorsOpenCloseLeft` / `DoorsOpenCloseRight` (0..1) may be the sim's second-man controls. |
| `LAMP_SM_DOORS_OPEN`, `LAMP_SM_DOOR_CLOSE` | Second-man door lamps | No sim controllers known. |

## Mappings to check in game

Confirmed in game or a clear name match, so they aren't flagged. The doors, sander, couplers, brake hold, DRA, AWS reset, reverser and wiper behaviour were all seen in the changes log:

| Panel control | Sim controller |
|---|---|
| `MASTER_KEY` | `MasterKey` |
| `BRAKE_HOLD` | `BrakeHold` (momentary, holds the brake at step 1 while held) |
| `COUPLE` | `Coupler` |
| `WHISTLE` | `DepotWhistle` (air whistle; not yet seen in a recording) |
| `DRA` | `DRA` |
| `SAND` | `SanderButton` |
| `AWS_RESET` | `MyAWSReset` (cab-side button like `MyHorn`; writing `AWSReset` directly did not clear a warning, the sim pulses it itself once `MyAWSReset` reaches 1) |
| `UNCOUPLE` | `UnCoupler` |
| `REVERSER` | `VirtualReverser` (0=OFF 1=F 2=N 3=R) |
| `DS_ALL_RELEASE` (with `DS_DOOR_RELEASE` held) | `DoorReleaseLeft` only (momentary): each cluster works its own side. See "Door release rule" below. |
| `DS_DOOR_CLOSE` | `DOODoorCloseLeft` and `DOODoorCloseRight` (momentary, one button closes both sides) |
| `WIPER` | `WiperSwitch` (0..3) |
| `CAB_LIGHT` | `CabLightsPush` (toggle: each press flips it) |
| `HORN` | `MyHorn` (UP = +1 high tone, DOWN = -1 low tone) |
| `SUNFLOWER` | `AWS` (mirrors the cab sunflower) |

These are guesses or need calibrating:

| Panel control | Sim controller | What to check |
|---|---|---|
| `LAMP_LINE` | `LineLight` | Real lamp (user, 2 Dec) = lit while there is power from the shoe or pantograph through to power available for the motors and electrics. `LineLight` read 0 in every dump while the train was powered, so it may be the wrong controller or inverted. Watch the line lamp in the cab. |
| `HANDLE` | `ThrottleAndBrake` | Sim range confirmed: -1 (E) to +1 (power 4) with a notch every 0.25. Still a straight line over the raw handle range; calibrate the nine detent readings and use a stepped curve. |
| `GAUGE_SPEEDO` | `MySpeedometerMPH` | Cab speedometer face runs 0-120 mph, so full needle travel = 120. Confirm your dial end stop matches. |
| `GAUGE_MR` | `MyMainAirPressure` | Cab m.r./b.c. dial runs 0-10 bar with two needles on one face. Changed 2 Dec from `MyMainReservoirPressure`, which read 9.9 and moved while the cab's own m.r. needle sat near 7.6; `MyMainAirPressure` read 7.6 in the dump. To confirm against a recording. |
| `GAUGE_BC` | `MyBrakeCylinderPressure` | Its own scale on the right of the m.r./b.c. face: 0 to 7 bar with 7 at the top, so full travel is 7 bar (the m.r. scale on the left is 0 to 10). The sim only reaches about 4.5 bar here. |
| `LAMP_DS_DOOR_CLOSE` | `DoorInterlockLight` | Guess: the door close / interlock lamp follows the sim's door interlock light. Not seen lit yet. |

## Train Sim World (HTTP API)

TSW has its own mapping file, `config\sim-mapping-tsw.json` (copied next to the exe), because its controller names are API paths such as `CurrentDrivableActor/Throttle(Lever).InputValue`, not RailDriver names. Choose **Train Sim World** in the app and it loads that file instead. Each train can expose different controls, so there is one file per train family (`sim-mapping-tsw.json` for the Medway Valley 375/3, `sim-mapping-tsw-hs375.json` for the High Speed 375/9, and any `sim-mapping-tsw*.json` you add). On connect the app scores every `sim-mapping-tsw*.json` by how many of its controllers exist on the train you are sitting in and uses the best match (the log says which).

1. Start Train Simulator World with the launch option `-HTTPAPI` (Steam: right-click the game, Properties, Launch Options). The first run writes `CommAPIKey.txt` under `Documents\My Games\TrainSimWorld...\Saved\Config`; the app finds it by itself, or you can set `settings.tswKeyFile`. The key changes when the game restarts.
2. Load a scenario and sit in the cab of the loco.
3. In the app choose **Train Sim World**. It connects by itself as soon as the game is ready, and reconnects if the connection drops. Turn on **Developer mode** (Settings > General), then press **Dump controllers**. That writes `tsw-controllers-dump.txt` beside the exe, listing every cab control and its current value.
4. Send the dump back; the mappings for the desk's controls are filled in from it, including the SDO release buttons.

The backend has been tested against the real game on a 375/3 and a 375/9.

## Door release rule

On the real train, **Door Release has to be held and All Release pressed with it**. Pressing either on its own does nothing. The PC does this, not the firmware: the panels just report the raw buttons.

- `DS_ALL_RELEASE` is mapped with a `chord` on `DS_DOOR_RELEASE` and `holdMs` 1000 (change it in `config\sim-mapping.json`).
- The sim's `DoorReleaseLeft` / `DoorReleaseRight` go to 1 only after both buttons have been held together for a second, and drop back to 0 as soon as either is let go.
- In Train Simulator Classic, All Release opens both sides. The SDO (selective door opening) release button is on the desk, but the feature exists only in TSW, not in Classic or RailDriver, so `DS_SDO_RELEASE` and `SM_SDO_RELEASE` are unmapped here and get mapped in the TSW backend.
- `DS_DOOR_RELEASE` has no sim control of its own; it is only the enable button.
- The second man's cluster (`SM_*`) is not mapped yet; see the unmapped table.

In the emulator you can't click two buttons at once with one mouse, so **Ctrl+click** a button to make it stay pressed (the label changes to "Held"), then hold the other one. Click it again to let go.

## Extra controls (30 Nov)
`HAZARD_BTN` and `WASH_BTN` (RIGHT) and the lamps `LAMP_SAFETY_ISO`, `LAMP_SAND`, `LAMP_FAULT_ACK`, `LAMP_DRA`, `LAMP_TSO` (CENTRE) exist on the desk but have no sim controller mapped yet; they show in the emulator's "Other controls" plate. Anti-icing and notice-board light are not fitted and are not defined.

## Confirmed by Brad (real 375 driver), 30 Nov
- **Doors:** Door Release and All Release must be pressed together for the doors to open; with both held, all doors on that side open. Door Close / Interlock closes them. The second man's side works the same, mirrored. (The PC already enforces the hold-together chord.)
- **Release lamps:** a red lamp sits behind each release button and lights while that button is pressed. Not in `panels.json` yet: it is probably just the button's own backlight, wired through its contact, so it may need no PC control. Question for Grok.
- **Interlock lamp (blue):** stays on until a door release is given, then goes out until Door Close is pressed. In TSW both lamps follow `CurrentDrivableActor.Property.LastBrakeHold` (3 Dec recording): -1 from the moment a release starts the doors moving until about 1 s after they finish closing (lamp dark), 3 with all doors closed and 2 while Brake Hold is held (lamp lit). Train-wide, so both lamps use it.
- **Power/brake handle:** B4 (emergency), B3, B2, B1, off/coast, P1, P2, P3, P4. This matches the notch table in `sim-mapping-tsw.json`.
- **Brake hold (`BRAKE_HOLD` button, the hill start / hill hold):** only works below 3 mph; pressed faster it does nothing. B1 is just the lightest brake notch, not hill start. TSW enforces it itself and only engages from stationary (user and recording, 3 Dec), so the PC adds nothing there. The Realism limit (3 mph) is for Classic, where the sim allows about 6 mph.

## Dial lights (speedometer and brake gauge)

`LAMP_SPEEDO` and `LAMP_BRAKE_GAUGE` are not mapped like other lamps. The mapping file has a `dialLights` section:

```json
"dialLights": {
  "enabledBy": "MasterKey",
  "controls": ["LAMP_SPEEDO", "LAMP_BRAKE_GAUGE"],
  "level": 255
}
```

- The sim says when the lights are *on*: while the `enabledBy` controller reads 0.5 or more. Leave `enabledBy` out for no sim condition.
- In **Settings** there are two tick boxes. **Controlled by the sim** (default): the sim decides. Untick it and **Dial lights on** becomes a manual switch. While the sim is in charge, that second box is greyed out and shows what the sim is doing (ticked = on).
- **Lamp brightness** (button and indicator lamps) is a fader, 0 to 100 percent. Only lamps whose hardware can dim respond. The two dial lights are plain on/off in the firmware, so they have no brightness setting.
- If the sim can't be read, the lights stay off while following the sim.

**Per sim:** in Train Simulator Classic the dial lights are switched on the touch screen train control unit, which is the `InstrumentLights` controller (0/1), so the Classic mapping uses `"enabledBy": "InstrumentLights"`. The Train Sim World files use the master key until a TSW instrument-light control is found (add it to the dump check).

## Full TSW dump

The normal TSW connection keeps only four endpoint kinds below the cab node (`InputValue`, `Function.GetCurrentOutputValue`, `Function.GetCurrentInputValue`, `Function.GetCurrentNotchIndex`), skips the whole `Simulation` subtree and stops at depth 5 or 1,500 nodes, so the normal dump can miss lamp and state endpoints. With Developer mode on, **Full TSW dump** reads every endpoint with none of those limits and writes `tsw-full-dump.txt` beside the exe (one sorted `path.Endpoint = value` line each). It can take a minute or more; use it once per train, then search the file for isolation, line, MCB and interlock states.


## Lamps the app works out itself (2 Dec)

- `LAMP_DRA`: follows the sim's own DRA state (the same controller the plunger writes, read back), so it lights when DRA is set in the sim or from the desk. If a mapping gives no lamp source, the app falls back to lighting it from the plunger.
- `LAMP_DS_DOOR_CLOSE` and `LAMP_SM_DOOR_CLOSE` (blue interlock lamps), Classic only: lit when every door side is closed and locked, dark from the moment a side starts opening until its closing sound has finished. Worked out from `DoorSoundLeft` and `DoorSoundRight` (+1 opening, -1 closing, 0 at rest), because `DoorInterlockLight` never moved in a recording. TSW is unchanged for now (candidate `HandleDoorInterlock`, unverified).
- `LAMP_LINE`, Classic only (3 Dec): kept lit whenever the sim is connected, by the `alwaysOn` list in `sim-mapping.json`, because `LineLight` stayed 0 even under power. Real rule (user): lit while there is power from the shoe or pantograph through to available for motors and electrics.
- TSW lamps mapped from the 3 Dec recording: `LAMP_DRA` follows `CurrentDrivableActor.Property.bIsDRA_Set`; `LAMP_TPWS_FAULT` (the middle TPWS lamp, Temporary Isolation / Fault) follows `AWS_TPWS.Property.bTemporaryIsolation_TPWS`; `LAMP_SAND` follows `bIsWheelSlip` (lit on wheelslip, not from the Sand button). `LAMP_LINE` follows `CurrentCollector_F.Property.bHasLocalSupply` (both collectors' `bHasLocalSupply` dropped to 0 under a dead section, 3 Dec 13:22:05). Still open in TSW: `LAMP_SAFETY_ISO` (combine TPWS, AWS and DSD isolation), `LAMP_TSO`, `LAMP_MCB_VCB`.
- The emulator shows speeds in mph and brake pressures in bar with one decimal (7.5 bar), converting whatever unit the sim gives (m/s, Pa, psi).
- `LAMP_SAFETY_ISO`, Classic: follows `DVDIsolate` (1 = isolated). Only the DVD isolation exists in Classic.
- `LAMP_SAFETY_ISO`, wherever the mapping does not drive it (TSW): the app lights it while the reverser is OFF (desk off), as in the real cab (user, 3 Dec). Isolating AWS, TPWS or DSD in the sim does not light it yet.
- Second man's doors, Classic: `SM_ALL_RELEASE` and `SM_SDO_RELEASE` (with `SM_DOOR_RELEASE` held 1 s) open the right side only, `DS_ALL_RELEASE` and `DS_SDO_RELEASE` the left side only (each cluster works its own side, user 3 Dec), `SM_DOOR_CLOSE` closes both sides. Classic has no true selective door opening, so the SDO buttons are an approximation.

## Controls list agreed 5 Dec 2026 (Grok and the user)

Removed: `FAULT_ACK` button (the `LAMP_FAULT_ACK` pulse now always runs its full 1 s), `EMERGENCY_STOP` (not on the desk; its mapping is gone from all three files), the speed set (already gone from the app). Added: `LAMP_HAZARD` (RIGHT, lit by the app while the latching `HAZARD_BTN` is on; `HAZARD_BTN` is now a Switch). There is no MCB/VCB button (the user and Grok, 5 Dec): `LAMP_MCB_VCB` is a lamp only and the app will light it when the shoes are up or, on trains with pantographs, the pans are down. `LAMP_SAFETY_ISO` still follows the reverser OFF in TSW; the user says it also lights when TPWS, AWS or DSD is isolated, which needs a recording with each isolated.

TSW, 6 Dec (unverified on the PC): `HAZARD_BTN` writes `HazardLights.InputValue`. `LAMP_MCB_VCB` follows `CurrentCollector_F.Property.bCircuitBreakerOpen` (0 -> 1 after Shoes_Up, back after Shoes_Down; `IsCollectorDeployed` never changes, so the first guess was wrong; 1 s hold-off; the 375/3 has no pantograph). `LAMP_LINE` lights when either collector has local supply (`orController`: on one 6 Dec recording only `CurrentCollector_B` ever reported it) and has a 1 s hold-off (`holdOffMs`, an output-binding option: drops to 0 are held back that long, rises are instant) because `bHasLocalSupply` flickers every 1-4 s over gapped track. Still to record: AWS, DSD and vigilance isolation (`AWS_Isolation`, `DSD_Isolation`, `VigilanceIsolation` read 1 normally) for the Safety isolated lamp.

`LAMP_HAZARD` blinks (about 1.5 flashes a second) while the latching `HAZARD_BTN` is on (user, 6 Dec: the real lamp blinks). The app does the blinking; the firmware just sets it on or off as told.


TSW Class 378 (6 Dec): `sim-mapping-tsw-378.json` is used on trains that have a `Pan_Up` control (`requiresControllers`; such a file wins over the general ones). On the 378 no collector supply flag ever moves, so the Line lamp follows the breaker instead: lit while `CurrentCollector_F.bCircuitBreakerOpen` is 0 (pan up). Behaviour over a dead section on the 378 is not recorded yet.

TSW Class 387 (6 Dec): `sim-mapping-tsw-387.json` is used on trains that have `DCPower_SystemSelect`. The shoe and pan buttons do nothing in the game; power comes from `CurrentCollector_AC` / `_DC`. Line lamp: `CurrentCollector_DC.bHasLocalSupply` (or AC), 1 s hold-off; it dropped for about 2 s through a dead section. MCB lamp: the lamp is lit only when both collectors' `bCircuitBreakerOpen` read 1 (new `andController` option: the lower of two readings). Brake hold is the Hill Start button (`HillStart`). DRA is the latching `DRASwitch`. Doors: hold `DoorRelease_L2` / `R2` and press `L1` / `R1`, close with `DoorClose_L` / `R`; the game enforces the hold, so the desk adds no chord. Right-hand doors are by symmetry with the left (no platform on that side in the recording).

Classic (TSC), 6 Dec recording: `LAMP_MCB_VCB` follows `AUD_VCB` inverted (1 shoes down, 0 the instant Shoes Up is pressed). The three TPWS lamps (`LAMP_TPWS_BRAKE`, `LAMP_TPWS_FAULT`, `LAMP_TSO`) light together for the self-test via `lampTest` on `AUD_TrainFaultAlarmTest` (1 from the reverser leaving OFF until about 2 s after the AWS reset). `ShoesPos` is 1 down and 0 up. `AWS` (the sunflower) drops to 0 when the reverser goes to OFF, back to 1 when it leaves OFF.

While the MCB/VCB lamp is lit the Line lamp is forced off (user, 6 Dec: with the MCB open there is no line), whatever the sim says. This holds for the mapped Line lamp (TSW) and the always-on one (Classic).

## From Brad (real 375 driver), 9 Dec

- **Hazard button:** flashes with the hazard lights (already done: `LAMP_HAZARD` blinks while the latching button is on).
- **Wash button:** sprays washer fluid over the windscreen. Nothing in the sims, so it stays unmapped.
- **TSO lamp:** lights yellow for 20 seconds after the Train Stop Override is pushed. The app does this itself (`LAMP_TSO` is lit for 20 s from the press, and also with the other TPWS lamps in the self-test).
- **Fault acknowledge lamp:** red during the MITRAC self-test and when there is a fault. For an urgent fault the button must be pressed to cancel the alarm; for a non-urgent fault the lamp lights with the alarm for 3 to 4 seconds and does not need pressing. The app only does the self-test part (the lamp flashes when the reverser leaves OFF); the sims give no fault signal.
- **Brake demand** is a lamp only, not a button. It lights when you fail to cancel the DSD or AWS, or on a TPWS activation, and goes out when the AWS is pressed after about a minute; then the train can be driven again. In TSW the lamp follows `bIsBrakeDemand_TPWS`, which covers the TPWS part only. The AWS and DSD parts need a recording (let an AWS warning go unanswered until the brakes apply, and leave the DSD unattended, with Record changes on) to find the sim signals.
