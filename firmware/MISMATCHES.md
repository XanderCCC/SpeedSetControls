# Protocol vs real-cab / pin-map mismatches

The firmware implements **PROTOCOL.md v1** and `panels.json` names as-is, so the SpeedSetControls PC app works now. The pin-map Google Doc and the real Class 375 / AP desk still differ in a few places, listed below. Names must stay unique across the three modules.

## LEFT

1. **Driver door cluster: resolved (30 Nov 2026).**
   Names now match `panels.json` / PROTOCOL.md section 9. Firmware mapping: Door Release → `DS_DOOR_RELEASE` (165 #1 bit 3), All Release → `DS_ALL_RELEASE` (bit 4), SDO Release → `DS_SDO_RELEASE` (165 #2 bit 4, first spare 165 input), Door Close / Interlock → `DS_DOOR_CLOSE` (bit 5). `DOOR_OPEN_L`, `DOOR_CLOSE_L`, `DOOR_OPEN_R` and `DOOR_CLOSE_R` are gone; a command using those names returns `ERR UNKNOWN_CONTROL`. The DS_* cluster is the left-side door buttons (names unchanged). Buttons are reported raw; door-hold logic stays on the PC.

2. **Door-cluster lamps: resolved (30 Nov 2026).**
   `LAMP_DS_DOORS_OPEN` is 595 #1 bit 0; `LAMP_DS_DOOR_CLOSE` is bit 3 (blue interlock, PC-driven 0..255). The red lamps in Door Release, All Release and SDO Release are wired through the button contact (backlight while pressed) and have no firmware outputs. 595 bits 1 and 2 stay unused.

3. **`CAB_LIGHT` kind: resolved (29 Nov 2026).**
   `panels.json` lists it as a Button. Firmware already reports 1 while held and 0 when released; the PC latches it for the sim.

4. **Notch LEDs: resolved.** They do not exist (markings are printed). Removed from firmware and panels.json on 29 Nov 2026.

## CENTRE

5. **Speed set: resolved.** `SPEEDSET_SW` is a Selector 0=DOWN, 1=OFF, 2=UP; firmware updated 29 Nov 2026.

6. **TSO button: resolved (30 Nov 2026).**
   The centre cluster has one TSO button, on 165 bit 7, reported as `TSO` (`I TSO 1` / `I TSO 0`). `TPWS_ACK` and `TPWS_OVERRIDE` are gone; a command using those names returns `ERR UNKNOWN_CONTROL`. `TPWS_ACK` never had a 165 bit, so no input was freed. `LAMP_TSO` is unchanged (595 bit 6).

7. **Centre lamps: resolved (30 Nov 2026).**
   Now in the protocol and firmware, on the planned 595 bits: `LAMP_DRA` (bit 0), `LAMP_SAND` (bit 1), `LAMP_FAULT_ACK` (bit 2), `LAMP_SPEEDO` (bit 3, speedometer light), `LAMP_TSO` (bit 6), `LAMP_SAFETY_ISO` (bit 7). `LAMP_TPWS_BRAKE` and `LAMP_TPWS_FAULT` stay on bits 4 and 5. `LAMP_BRAKE_GAUGE` is a separate output on D14 (on/off; D14 has no hardware PWM). The two dial lights are not merged.

8. **DRA kind: resolved (29 Nov 2026).**
   `panels.json` lists it as a Switch. Firmware already reports the latched 165 contact as 0/1.

## RIGHT

9. **Right-side door cluster: resolved (30 Nov 2026).**
   Names now match `panels.json`. Firmware mapping: Door Release → `SM_DOOR_RELEASE` (D2), All Release → `SM_ALL_RELEASE` (D3), SDO Release → `SM_SDO_RELEASE` (A0 / D18), Door Close / Interlock → `SM_DOOR_CLOSE` (D4, unchanged). `SM_DOOR_OPEN` is gone; a command using that name returns `ERR UNKNOWN_CONTROL`. The SM_* cluster is the right-side door buttons (names unchanged). Buttons are reported raw; door-hold logic stays on the PC.

10. **Right-side door-cluster lamps: resolved (30 Nov 2026).**
    `LAMP_SM_DOORS_OPEN` is D15; `LAMP_SM_DOOR_CLOSE` is D1 (blue interlock, PC-driven 0..255). Both are off at power-up, on `ALLOFF`, and on the 3 s link timeout. The red lamps in Door Release, All Release and SDO Release are wired through the button contact and have no firmware outputs. D16 and D0 stay unused, held low, and are free to reuse.

11. **Wash and hazard: resolved (30 Nov 2026).**
    `HAZARD_BTN` is A1, `WASH_BTN` is A2, both INPUT_PULLUP, active low, reported raw (including after `SYNC`). The PC decides latch/toggle for hazard. Neither is mapped in the sim yet.

## Names the protocol has that the pin-map does not

| Protocol name | Module | Firmware behaviour |
|---------------|--------|--------------------|
| `LAMP_TPWS_FAULT` | CENTRE | Used for the temp-ISO / fault lamp (reasonable match) |

Door-cluster names now match `panels.json` (`DS_*` on LEFT = left-side doors, `SM_*` on RIGHT = right-side doors). `DS_SDO_RELEASE` is on 165 #2 bit 4 and `SM_SDO_RELEASE` is on A0; those pins were previously spare.

## Hardware the pin-map has that the protocol does not name

- LEFT / RIGHT: no firmware outputs for the red release-button lamps (they are wired through the button contact). 595 #1 bits 1–2 and RIGHT D16/D0 stay unused.
- CENTRE: anti-icing and the notice board light are not fitted.
