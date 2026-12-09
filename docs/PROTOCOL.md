# Speed Set Controls serial protocol — version 1

How the PC app talks to the four Arduino Pro Micro units (the desk panels LEFT, CENTRE, RIGHT and the driving controls unit PBC). One protocol, one USB serial port per module. Everything is plain ASCII lines so you can test a module from any serial terminal.

The PC-side implementation is `src/SpeedSetControls.Core/Protocol/` (parser, formatter, message types, unit tests). If this document and the code disagree, that is a bug — fix one of them.

## 1. Transport

| | |
|---|---|
| Link | USB CDC serial (the Pro Micro's native USB) |
| Settings | 115200 baud, 8N1, no flow control |
| Line ending | PC → module: `\n`. Module → PC: `\n` or `\r\n` (the PC accepts either) |
| Encoding | 7-bit ASCII |
| Max line length | 96 characters, excluding the terminator |
| Case | Verbs and control names are **UPPER CASE** and case-sensitive |
| Separator | One or more spaces between fields |

Two Pro Micro gotchas:

- The PC **must assert DTR** when opening the port, otherwise a 32u4 board's `Serial` never sends anything. (`SerialPort.DtrEnable = true`.)
- Never open the port at **1200 baud**. That is the "touch" that reboots a 32u4 into its bootloader.

Lines that are empty or start with `#` are ignored by both sides. Firmware can use `# ...` for quick debugging prints that the app will not treat as errors.

## 2. Line format

```
VERB [arg] [arg] ...
```

Integers are decimal, optional leading `-`, no decimal point. Control names are 1–24 characters of `A-Z`, `0-9`, `_`.

## 3. Module → PC messages

| Line | Meaning |
|---|---|
| `ID <module> <firmware> <protocol>` | Identity. `<module>` is `LEFT`, `CENTRE`, `RIGHT` or `PBC`. `<firmware>` is a version string with no spaces (e.g. `0.1.0`). `<protocol>` is this document's version (`1`). |
| `I <control> <value>` | An input changed, or is being reported because of `SYNC`. |
| `PONG` | Reply to `PING`. |
| `ERR <code> [detail]` | The module rejected a command. See §6. |
| `LOG <text>` | Free-text diagnostic. Shown in the debug window and log file. |

## 4. PC → module commands

| Line | Meaning |
|---|---|
| `WHO` | "Identify yourself." Module replies with `ID`. |
| `SYNC` | Report every input once, as `I` lines. Used right after the handshake so the PC starts with the true state of every switch and the handle. |
| `L <control> <0..255>` | Set an LED or lamp. 0 = off. Simple on/off lamps treat any non-zero value as on; PWM-capable LEDs use it as brightness. |
| `G <control> <0..1000>` | Move a gauge to a position, in **per-mille of full scale** (0 = needle at zero stop, 1000 = full scale). The module converts to motor steps, applies its own calibration, and applies acceleration limits. Last command wins. |
| `ALLOFF` | All LEDs off. Gauges are not moved. |
| `HOME` | Re-home all gauges (sweep to the zero stop, return to 0). |
| `PING` | Keep-alive. Module replies `PONG`. |

Commands are **not acknowledged** on success; that keeps traffic low. A rejected command produces `ERR`.

## 5. Connection sequence

```
PC opens port (115200, DTR on)
PC  → WHO            repeated every 500 ms
Mod → ID LEFT 0.1.0 1
PC  checks <module> is one it wants and <protocol> == 1
PC  → SYNC
Mod → I MASTER_KEY 0
Mod → I REVERSER 0
Mod → I HANDLE 512
Mod → ...            one line per input
PC  → L / G ...      PC now writes the initial output state
PC  → PING           every 1 s from here on
Mod → PONG
```

- The PC gives up on a port if no valid `ID` arrives within 4 s of opening it, and moves on to the next port.
- A module may also send `ID ...` on its own when it boots or when the port opens. The PC accepts it.
- The PC ignores malformed lines for the first second after opening a port (a 32u4 can emit junk or a partial line then).
- The PC identifies modules **only by the ID they report**, never by COM port number, so it does not matter which USB socket each is plugged into.

### Keep-alive and fail-safe

- The PC sends `PING` once per second.
- If the PC sees no `PONG` for **3 s**, it treats the module as disconnected and starts the connection sequence again.
- If the module sees no line at all from the PC for **3 s**, it must go to a safe state: all LEDs off, all gauges to 0, and wait for a new `WHO`. This stops needles and lamps sticking at their last values when the PC app crashes or the app is closed.

## 6. Errors

`ERR <code> [detail]`. A module must **never** crash, hang or reset on bad input; it replies with `ERR` and carries on.

| Code | When | Example |
|---|---|---|
| `BAD_CMD` | Unknown verb | `ERR BAD_CMD FOO` |
| `BAD_ARG` | Wrong argument count, or not an integer | `ERR BAD_ARG G` |
| `UNKNOWN_CONTROL` | Name not known to this module, or wrong kind (e.g. `L` on a gauge) | `ERR UNKNOWN_CONTROL LAMP_NOPE` |
| `RANGE` | Value outside the legal range | `ERR RANGE GAUGE_MR 5000` |

## 7. Input behaviour (firmware obligations)

- **Debounce** buttons and switches. 10 ms stable is a sensible default. Send an `I` line only when the debounced value *changes*.
- **Buttons** send `1` on press and `0` on release. **Switches** send their latched state. **Selectors** (reverser, horn, wiper) send the position index; the module decodes however the rotary or lever is wired.
- **Analogue handle**: send the raw 10-bit reading (`0..1023`), no scaling or notch decoding in firmware. Smooth it a little (a few samples) and report only when it has moved by at least 3 counts from the last reported value, at most 50 lines per second. All calibration and notch logic lives on the PC so you can tune it without reflashing.
- Report every input after `SYNC`.

## 8. Output behaviour (firmware obligations)

- Update LEDs immediately.
- Gauges move smoothly: apply acceleration/deceleration so the stepper does not stall or skip.
- Home all gauges at power-up, and again on `HOME`.
- Drive gauge motion from a fast loop or timer; do not block `loop()` while a needle moves, or serial input will back up (the Pro Micro's receive buffer is only 64 bytes).
- The PC sends gauge updates only when the target changes, at most about 20 per second per gauge.

## 9. Controls

Generated from `src/SpeedSetControls.Core/Definitions/panels.json`. That file is the single source of truth: the emulator, the mapping config and this table are all driven from it.

Value ranges: Button/Switch `0..1`, Analog `0..1023`, LED `0..255`, Gauge `0..1000`.

### Left panel (`LEFT`)

**Inputs (module → PC, `I`)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `DS_DOOR_RELEASE` | Button | 0 released, 1 pressed | Door release (driver) |
| `DS_ALL_RELEASE` | Button | 0 released, 1 pressed | All release (driver) |
| `DS_SDO_RELEASE` | Button | 0 released, 1 pressed | SDO release (driver) |
| `DS_DOOR_CLOSE` | Button | 0 released, 1 pressed | Door close / interlock (driver) |
| `CAB_LIGHT` | Button | 0 released, 1 pressed | Cab light |
| `WHISTLE` | Button | 0 released, 1 pressed | Whistle |
| `COUPLE` | Button | 0 released, 1 pressed | Couple |

**Outputs (PC → module)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `LAMP_MCB_VCB` | Led | 0 off .. 255 full | MCB/VCB lamp |
| `LAMP_LINE` | Led | 0 off .. 255 full | Line lamp |
| `SUNFLOWER` | Led | 0 off .. 255 full | AWS sunflower |
| `LAMP_DS_DOORS_OPEN` | Led | 0 off .. 255 full | Doors open lamp (driver) |
| `LAMP_DS_DOOR_CLOSE` | Led | 0 off .. 255 full | Door close / interlock lamp (driver) |

### Centre panel (`CENTRE`)

**Inputs (module → PC, `I`)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `TSO` | Button | 0 released, 1 pressed | Train stop override (TSO) |
| `ANTI_ICE_BTN` | Button | 0 released, 1 pressed | Anti-icing button. The firmware just reports press and release; the PC times the hold (about 2 s) and drives `LAMP_ANTI_ICE` |
| `DRA` | Switch | 0 off, 1 on | DRA |
| `SAND` | Button | 0 released, 1 pressed | Sand |
| `AWS_RESET` | Button | 0 released, 1 pressed | AWS reset |

**Outputs (PC → module)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `GAUGE_SPEEDO` | Gauge | 0..1000 per-mille | Speedometer |
| `GAUGE_MR` | Gauge | 0..1000 per-mille | Main reservoir |
| `GAUGE_BC` | Gauge | 0..1000 per-mille | Brake cylinder |
| `LAMP_SPEEDO` | Led | 0 off .. 255 full | Speedometer light |
| `LAMP_BRAKE_GAUGE` | Led | 0 off .. 255 full | Brake gauge (MR/BC dial) light |
| `LAMP_TPWS_BRAKE` | Led | 0 off .. 255 full | TPWS brake demand |
| `LAMP_TPWS_FAULT` | Led | 0 off .. 255 full | TPWS fault / temporary isolation |
| `LAMP_SAFETY_ISO` | Led | 0 off .. 255 full | Safety systems isolated lamp |
| `LAMP_ANTI_ICE` | Led | 0 off .. 255 full | Anti-icing lamp (yellow). Driven by the PC from `ANTI_ICE_BTN`, not by the sim |
| `LAMP_SAND` | Led | 0 off .. 255 full | Sand lamp |
| `LAMP_FAULT_ACK` | Led | 0 off .. 255 full | Fault acknowledge lamp |
| `LAMP_DRA` | Led | 0 off .. 255 full | DRA lamp |
| `LAMP_TSO` | Led | 0 off .. 255 full | TPWS override (TSO) lamp |

### Right panel (`RIGHT`)

**Inputs (module → PC, `I`)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `SM_DOOR_RELEASE` | Button | 0 released, 1 pressed | Door release (second man) |
| `SM_ALL_RELEASE` | Button | 0 released, 1 pressed | All release (second man) |
| `SM_SDO_RELEASE` | Button | 0 released, 1 pressed | SDO release (second man) |
| `SM_DOOR_CLOSE` | Button | 0 released, 1 pressed | Door close / interlock (second man) |
| `UNCOUPLE` | Button | 0 released, 1 pressed | Uncouple |
| `HORN` | Selector | 0=CENTRE, 1=UP, 2=DOWN | Horn lever |
| `WIPER` | Selector | 0=OFF, 1=INT, 2=SLOW, 3=FAST | Wiper rotary |
| `HAZARD_BTN` | Switch | 0 off, 1 on | Hazard lights button (latching, lit): report its latched state |
| `WASH_BTN` | Button | 0 released, 1 pressed | Wash |

**Outputs (PC → module)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `LAMP_SM_DOORS_OPEN` | Led | 0 off .. 255 full | Doors open lamp (second man) |
| `LAMP_SM_DOOR_CLOSE` | Led | 0 off .. 255 full | Door close / interlock lamp (second man) |
| `LAMP_HAZARD` | Led | 0 off .. 255 full | Hazard lights lamp (lit while the latching button is on; PC-driven) |

### Driving controls (`PBC`)

The power/brake handle, reverser, master key and brake hold, on their own unit so it can also be used without the desk. Inputs only (no lamps or gauges).

**Inputs (module → PC, `I`)**

| Name | Kind | Values | Description |
|---|---|---|---|
| `MASTER_KEY` | Switch | 0 off, 1 on | Master key |
| `REVERSER` | Selector | 0=OFF, 1=F, 2=N, 3=R | Reverser |
| `HANDLE` | Analog | raw 0..1023 | Power/brake handle |
| `BRAKE_HOLD` | Button | 0 released, 1 pressed | Brake hold |

### Assumptions to check against your wiring

These names and counts were guessed from your description. Change `panels.json` (and the firmware) if the real hardware differs:

- Door clusters (driver and second man), from the "375 Cab for SIM" doc: three red momentary buttons each (Door Release, All Release, SDO Release), one doors-open indicator lamp, and a blue Door Close / Interlock button that lights when the doors are interlocked. The firmware just reports the raw buttons. The PC applies the real-train rule: Door Release must be held together with All Release (or SDO Release) for about a second before the sim is told (see `docs/MAPPING.md`).
- MCB/VCB is a lamp only (`LAMP_MCB_VCB`, no button; confirmed 5 Dec), plus a separate `LAMP_LINE` (also lamp only).
- TPWS: one button, the Train Stop Override (`TSO`, with its own lamp `LAMP_TSO`), and two lamps (brake demand, fault). There is no separate TPWS acknowledge button.
- Horn lever has three positions (centre, up, down); wiper rotary has four (OFF, INT, SLOW, FAST).
- There is no emergency stop button and no fault acknowledge button on the desk (agreed 5 Dec); `LAMP_FAULT_ACK` stays as a lamp only. There is no speed set.
- The AWS sunflower is driven as an on/off output (`SUNFLOWER`).

To add a control: add an entry to `panels.json`, then handle the same name in the firmware. Names must be unique across all four modules.

## 10. Example session

```
PC  → WHO
Mod → ID CENTRE 0.1.0 1
PC  → SYNC
Mod → I DRA 0
...
PC  → G GAUGE_SPEEDO 0
PC  → L LAMP_TPWS_FAULT 0
PC  → PING
Mod → PONG
Mod → I SAND 1                  (driver presses sand)
Mod → I SAND 0                  (driver releases)
PC  → G GAUGE_SPEEDO 312        (sim speed changes, ~31% of scale)
PC  → G GAUGE_SPEEDO 999
PC  → G GAUGE_SPEEDO 1500
Mod → ERR RANGE GAUGE_SPEEDO 1500
```

## 11. Versioning

`<protocol>` in the `ID` line is an integer. The PC refuses a module whose version differs from its own and says so in the debug window. Adding a control to `panels.json` does not change the version. Changing the meaning of a verb or adding a required verb does.
