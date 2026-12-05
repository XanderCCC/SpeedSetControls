> **Superseded the same evening:** the list was agreed with Grok and the user and the app changed to match (see the end of `docs/MAPPING.md`). `FAULT_ACK` and `EMERGENCY_STOP` are gone; `LAMP_HAZARD` is added (an `MCB_VCB` button was added then dropped again: the white item is a lamp only); `HAZARD_BTN` is a Switch. The tables below are the state before that change.

# Controls review: the app's current understanding (5 Dec 2026)

Reply to GitHub issue #2. Generated from `panels.json` (47 controls: LEFT 16, CENTRE 19, RIGHT 12) and the three sim mapping files (`sim-mapping.json` Classic, `sim-mapping-tsw.json` and `sim-mapping-tsw-hs375.json` TSW; the two TSW files agree on everything below). Protocol stays at version 1. Nothing is being changed while the hold is on.

Kinds: Button = momentary 0/1, Switch = latching 0/1, Selector = position number, Analog = raw 0..1023, Led = `L name 0..255`, Gauge = `G name 0..1000` per-mille of full scale.

### LEFT

| Wire name | Kind | Classic sim control | TSW sim control | Notes / app logic |
|---|---|---|---|---|
| `MASTER_KEY` | Switch | `MasterKey` | `MasterKey.InputValue` | Latching key switch. |
| `REVERSER` | Selector (OFF/F/N/R) | `VirtualReverser` | `Reverser.InputValue` | Panel 0..3 = OFF, F, N, R. TSW curve turns it into the game values. App: leaving OFF fires the fault-ack lamp pulse; OFF lights the safety-isolated lamp. |
| `HANDLE` | Analog | `ThrottleAndBrake` | `PowerHandle.InputValue` | Raw 0..1023. App does calibration, deadband, invert and notch learning (Settings). |
| `BRAKE_HOLD` | Button | `BrakeHold` | `BrakeHold.InputValue` | Classic: app only allows it below a speed limit (Realism). TSW: the game only engages it when stationary. |
| `DS_DOOR_RELEASE` | Button | - | - | Enable button of the left release chord; no sim control of its own. The app reads it. |
| `DS_ALL_RELEASE` | Button | `DoorReleaseLeft` | `DoorAllRelease_L.InputValue` | Chord: DS_DOOR_RELEASE held, then this pressed within 1 s. Left doors only. Classic: DoorReleaseLeft. |
| `DS_SDO_RELEASE` | Button | `DoorReleaseLeft` | `DoorSDO_L.InputValue` | Same chord. Classic has no selective opening, so it opens all left doors. TSW: DoorSDO_L. |
| `DS_DOOR_CLOSE` | Button | `DOODoorCloseRight` | `DoorClose_L.InputValue` | Momentary. Classic: left and right close controllers both pulsed (one button closes both). TSW: left side only. |
| `CAB_LIGHT` | Button | `CabLightsPush` | `CabLight_R.InputValue` | Classic: CabLightsPush latching, the app toggles it per press. TSW: CabLight_R momentary. |
| `WHISTLE` | Button | `DepotWhistle` | `DepotWhistle.InputValue` | Depot whistle. |
| `COUPLE` | Button | `Coupler` | `Couple.InputValue` | Momentary. TSW recording 3 Dec confirmed 0-1-0. |
| `LAMP_MCB_VCB` | Led | - | - | No sim signal. TSW real rule (user): lit when MCB disconnected and no power on the line. Not driven yet. |
| `LAMP_LINE` | Led | - | `CurrentCollector_F.Property.bHasLocalSupply` | Classic: always on (alwaysOn). TSW: front collector bHasLocalSupply (went 1 to 0 under a dead section, 3 Dec). |
| `SUNFLOWER` | Led | `AWS` | `AWS_TPWS.Property.AWS_SunflowerState` | AWS sunflower. Classic: AWS. TSW: AWS_SunflowerState. |
| `LAMP_DS_DOORS_OPEN` | Led | - | `PassengerDoor_FL.Function.GetCurrentOutputValue` | App-made on Classic from DoorSoundLeft (opening, open or closing). TSW: left passenger door output. |
| `LAMP_DS_DOOR_CLOSE` | Led | - | `Property.LastBrakeHold` | Blue interlock. Classic: app-made from the door sounds, lit when all doors closed. TSW: LastBrakeHold (drops to -1 while a door is open or closing). Stays lit with doors closed even with the desk off. |

### CENTRE

| Wire name | Kind | Classic sim control | TSW sim control | Notes / app logic |
|---|---|---|---|---|
| `GAUGE_SPEEDO` | Gauge | `MySpeedometerMPH` | `Function.HUD_GetSpeed` | Per-mille of 120 mph. App adds speedo waver and junction kicks (Realism, off by default). |
| `LAMP_SPEEDO` | Led | - | - | Dial light. App: follows the sim (Classic InstrumentLights) or a manual Settings switch. Not mapped in TSW. |
| `LAMP_BRAKE_GAUGE` | Led | - | - | Dial light, same rule as LAMP_SPEEDO. |
| `GAUGE_MR` | Gauge | `MyMainAirPressure` | - | Per-mille of 10 bar. TSW 375 reports no reservoir, so the app can run a simulated one (Realism). |
| `GAUGE_BC` | Gauge | `MyBrakeCylinderPressure` | `Function.HUD_GetBrakeGauge_1` | Per-mille of 7 bar. App applies needle weight (Realism). |
| `TSO` | Button | - | `TPWS_Override.InputValue` | Train stop override button. TSW only (TPWS_Override). |
| `LAMP_TPWS_BRAKE` | Led | - | `AWS_TPWS.Property.bIsBrakeDemand_TPWS` | TSW: bIsBrakeDemand_TPWS. Classic: none. |
| `LAMP_TPWS_FAULT` | Led | - | `AWS_TPWS.Property.bTemporaryIsolation_TPWS` | TSW: bTemporaryIsolation_TPWS (lit when TPWS isolated). |
| `LAMP_SAFETY_ISO` | Led | `DVDIsolate` | - | Classic: DVDIsolate. TSW: app-made, lit while the game reverser is OFF (user, 3 Dec). Real isolation of AWS, TPWS or DSD does not light it yet. |
| `LAMP_SAND` | Led | - | `Property.bIsWheelSlip` | TSW: bIsWheelSlip. Classic: none. |
| `ANTI_ICE_BTN` | Button | - | - | No sim function. App times a hold of about 2 s and toggles LAMP_ANTI_ICE. |
| `LAMP_ANTI_ICE` | Led | - | - | Yellow. App-made, from the ANTI_ICE_BTN hold toggle. |
| `LAMP_FAULT_ACK` | Led | - | - | App-made: lit 1.35 s when the reverser leaves OFF, out early on FAULT_ACK, off when the sim is not connected. |
| `LAMP_DRA` | Led | `DRA` | `Property.bIsDRA_Set` | TSW: bIsDRA_Set. Classic: DRA state. Derived from the DRA switch if the sim gives nothing. |
| `LAMP_TSO` | Led | - | - | No sim signal found. Not driven. |
| `DRA` | Switch | `DRA` | `DRA_Button.InputValue` | Latching plunger. Sent as a steady 0 or 1. |
| `SAND` | Button | `SanderButton` | `Sand.InputValue` | Momentary sander. |
| `FAULT_ACK` | Button | - | - | No sim control. App only uses it to end the LAMP_FAULT_ACK pulse early. |
| `AWS_RESET` | Button | `MyAWSReset` | `AWS_Button.InputValue` | Momentary AWS acknowledge. |

### RIGHT

| Wire name | Kind | Classic sim control | TSW sim control | Notes / app logic |
|---|---|---|---|---|
| `SM_DOOR_RELEASE` | Button | - | - | Enable button of the right release chord. App reads it. |
| `SM_ALL_RELEASE` | Button | `DoorReleaseRight` | `DoorAllRelease_R.InputValue` | Chord with SM_DOOR_RELEASE. Right doors only. |
| `SM_SDO_RELEASE` | Button | `DoorReleaseRight` | `DoorSDO_R.InputValue` | Chord with SM_DOOR_RELEASE. Classic opens all right doors. |
| `SM_DOOR_CLOSE` | Button | `DOODoorCloseRight` | `DoorClose_R.InputValue` | Momentary. Classic: both sides. TSW: right side only. |
| `UNCOUPLE` | Button | `UnCoupler` | `Uncouple.InputValue` | Momentary. |
| `HORN` | Selector (CENTRE/UP/DOWN) | `MyHorn` | `Horn.InputValue` | Selector CENTRE / UP / DOWN = 0/1/2, mapped to 0, +1 (high), -1 (low). |
| `WIPER` | Selector (OFF/INT/SLOW/FAST) | `WiperSwitch` | `Wiper.InputValue` | OFF / INT / SLOW / FAST = 0..3. |
| `HAZARD_BTN` | Button | - | - | No sim control found (Classic may be keyboard only). Not mapped. |
| `WASH_BTN` | Button | - | - | No sim function, by design. Button does nothing. |
| `EMERGENCY_STOP` | Switch | `EmergencyStop` | `EmergencyBrake_L.InputValue` | Wired from its normally-closed contact: wire value 1 while pressed. |
| `LAMP_SM_DOORS_OPEN` | Led | - | `PassengerDoor_FR.Function.GetCurrentOutputValue` | As LAMP_DS_DOORS_OPEN for the right side. |
| `LAMP_SM_DOOR_CLOSE` | Led | - | `Property.LastBrakeHold` | As LAMP_DS_DOOR_CLOSE. |

## Things the app does that are not a control

- **Lamp values** are 0..255 on the wire. On/off lamps can treat any non-zero value as on. A brightness fader exists in Settings, default 100%.
- **Self-test** on connect: the app sends `L name` for every lamp the module owns (on and off a few times) and sweeps the gauges. A control the firmware does not know gets `ERR UNKNOWN_CONTROL`, which the app logs and carries on from. That is what `LAMP_ANTI_ICE` showed on the bench.
- **Safe state:** when the sim is disconnected the app eases lamps and needles to zero over about 1.5 s. When the app stops it sends zeros. The firmware fail-safe covers the cable being pulled (3 s with no PING).
- **Keepalive:** `PING` every 1 s, 3 s link timeout. The app also sends `WHO` to every candidate port, then `SYNC` after `ID`.
- **Holds and chords:** door release chord (enable button held, then All or SDO pressed within 1000 ms), anti-ice 2 s hold toggle.
- **Realism options (all optional, in Settings):** brake gauge needle weight, Brake hold speed limit (Classic), simulated main reservoir (TSW), speedo waver.
- **Inputs the app ignores:** any input from a module that is not that module's own control (for example `I WHISTLE` from a CENTRE ID gives "module sent an input it does not own"). Out-of-range values are also dropped with a diagnostic.

## Anything the app sends or expects that is not in `panels.json`

Nothing. The app only sends control names that are in `panels.json` (it is built from it). `LAMP_ANTI_ICE` and `ANTI_ICE_BTN` are in `panels.json` (CENTRE) and were added on 2 Dec; the bench sketch just does not have them yet. There are **no** `SPEEDSET_SW`, `SPEEDSET_BTN` or `GAUGE_SPEEDSET` in the app any more (removed in commit d684105).

## Where I think the firmware and the app disagree

1. **Speed set.** Grok's note says CENTRE 0.1.0 reports `SPEEDSET_SW` and `SPEEDSET_BTN` again. The app does not have those controls, so the real CENTRE firmware would trigger "input it does not own" diagnostics for them. Harmless, but the list should agree.
2. **FAULT_ACK.** Still a CENTRE button in `panels.json`; the app uses it only to end the 1.35 s lamp pulse early. If the real desk has no fault acknowledge button (the user said it is a lamp only), the control can go and the lamp logic simplifies.
3. **WHISTLE** is LEFT in `panels.json`. A CENTRE bench with a whistle button needs the LEFT sketch.
4. **LAMP_ANTI_ICE / ANTI_ICE_BTN:** in the app but not in the bench sketch.

## What I am unsure about

- **Hazard** (`HAZARD_BTN`): no sim control found in TSW; Classic may be a keyboard hotkey only. Not mapped.
- **MCB/VCB lamp:** no sim signal. Real rule (the user, 2 Dec): lit when the MCB is disconnected and there is no power on the line. Could be derived on TSW from `bHasLocalSupply` and the MCB switches.
- **TSO lamp** (`LAMP_TSO`): no sim signal found.
- **Safety isolated:** real rule is lit when DSD, TPWS or AWS is isolated. The app lights it from the reverser being OFF only. A recording with each isolated for about 10 s is needed.
- **Dial lights:** TSW has no instrument-light control found, so the app drives them from the Settings switch.
- **Wash button:** no sim function in either sim.
- **Numeric window under the speedo:** no sim mapping, not in `panels.json`.
- **Door release chord:** the real cab rule came from the driver (Brad); how the SDO selection behaves in TSW is only partly tested.
