# Protocol vs real-cab / pin-map mismatches

The firmware implements **PROTOCOL.md v1** and `panels.json` names as-is, so the CabDesk PC app works now.

**5 Dec 2026 (firmware 0.2.0, all three modules):** matched to the agreed controls list (GitHub issue #2, Squishy confirmed), with one later correction: there is no `MCB_VCB` button, only `LAMP_MCB_VCB`. New name the firmware uses that `panels.json` on GitHub does not list yet (Claude is adding it): `LAMP_HAZARD` (RIGHT lamp). `ANTI_ICE_BTN` and `LAMP_ANTI_ICE` are already in `panels.json`. Until Claude updates `panels.json`, the self-test will not light `LAMP_HAZARD`. The pin-map Google Doc and the real Class 375 / AP desk still differ in a few places, listed below. Names must stay unique across the three modules.

## LEFT

1. **Driver door cluster: resolved (30 Nov 2026).**
   Names now match `panels.json` / PROTOCOL.md section 9. Firmware mapping: Door Release → `DS_DOOR_RELEASE` (165 #1 bit 3), All Release → `DS_ALL_RELEASE` (bit 4), SDO Release → `DS_SDO_RELEASE` (165 #2 bit 4, first spare 165 input), Door Close / Interlock → `DS_DOOR_CLOSE` (bit 5). `DOOR_OPEN_L`, `DOOR_CLOSE_L`, `DOOR_OPEN_R` and `DOOR_CLOSE_R` are gone; a command using those names returns `ERR UNKNOWN_CONTROL`. The DS_* cluster is the left-side door buttons (names unchanged). Buttons are reported raw; door-hold logic stays on the PC.

2. **Door-cluster lamps: resolved (30 Nov 2026).**
   `LAMP_DS_DOORS_OPEN` is 595 #1 bit 0; `LAMP_DS_DOOR_CLOSE` is bit 3 (blue interlock, PC-driven 0..255). The red lamps in Door Release, All Release and SDO Release are wired through the button contact (backlight while pressed) and have no firmware outputs. 595 bits 1 and 2 stay unused.

3. **`CAB_LIGHT` kind: resolved (29 Nov 2026).**
   `panels.json` lists it as a Button. Firmware already reports 1 while held and 0 when released; the PC latches it for the sim.

4. **Notch LEDs: resolved.** They do not exist (markings are printed). Removed from firmware and panels.json on 29 Nov 2026.

## CENTRE

5. **Speed set and the fault-acknowledge button: removed (3 Dec 2026, in the 0.2.0 build).** Squishy confirmed the desk has no speed set. `SPEEDSET_SW` and `SPEEDSET_BTN` are gone from the firmware. The `FAULT_ACK` button is gone too: fault acknowledge is a lamp only (`LAMP_FAULT_ACK` stays, 595 bit 2). 165 bit 2 now carries `ANTI_ICE_BTN` (item 12); bits 3–5 are spare.
   Note: the copy on Squishy's PC was put back to the 30 Nov sketch (0.1.0) on 4 Dec to match the app; 0.2.0 replaces that once copied over.

6. **TSO button: resolved (30 Nov 2026).**
   The centre cluster has one TSO button, on 165 bit 7, reported as `TSO` (`I TSO 1` / `I TSO 0`). `TPWS_ACK` and `TPWS_OVERRIDE` are gone; a command using those names returns `ERR UNKNOWN_CONTROL`. `TPWS_ACK` never had a 165 bit, so no input was freed. `LAMP_TSO` is unchanged (595 bit 6).

7. **Centre lamps: resolved (30 Nov 2026).**
   Now in the protocol and firmware, on the planned 595 bits: `LAMP_DRA` (bit 0), `LAMP_SAND` (bit 1), `LAMP_FAULT_ACK` (bit 2), `LAMP_SPEEDO` (bit 3, speedometer light), `LAMP_TSO` (bit 6), `LAMP_SAFETY_ISO` (bit 7). `LAMP_TPWS_BRAKE` and `LAMP_TPWS_FAULT` stay on bits 4 and 5. `LAMP_BRAKE_GAUGE` is a separate output on D14 (on/off; D14 has no hardware PWM). The two dial lights are not merged.

8. **DRA kind: resolved (29 Nov 2026).**
   `panels.json` lists it as a Switch. Firmware already reports the latched 165 contact as 0/1.

12. **Anti-icing: added (5 Dec 2026, 0.2.0).**
   `ANTI_ICE_BTN` (Button, exact name and kind from `panels.json`) is on 74HC165 bit 2, reported raw (`I ANTI_ICE_BTN 1` / `0`). There is no hold timing and no latching in the firmware: the PC times the ~2 s hold and decides. `LAMP_ANTI_ICE` (Led, yellow) is on spare MCU pin **D15**, on/off only (D15 has no hardware PWM), off at power-up, on `ALLOFF` and on the 3 s link timeout. All eight 595 bits were already used, which is why the lamp is on an MCU pin. The black rotary near the button is a dummy and has no input.

## PBC (9 Dec 2026, new module, 0.3.0)

15. **Driving controls moved from LEFT to PBC.**
   `MASTER_KEY`, `REVERSER`, `HANDLE` and `BRAKE_HOLD` are now owned by the new standalone `PBC` module (`panels.json` module `PBC`, GitHub issue #2). Names, kinds and ranges are unchanged. LEFT 0.3.0 no longer reads or sends them (165 #1 bits 6-7, 165 #2 bits 8-11 and A0 are now spare, wiring not renumbered). PBC has no shift register: direct pins D2 key, D3 brake hold, D4/D5/D6 reverser F/N/R (OFF = none grounded for 150 ms), A0 handle. **The pin map is a first guess for Squishy to check against the real parts.** The Google pin-map doc still lists these four under LEFT and the 74HC165 chain; it is out of date for them.

## LEFT (5 Dec 2026 addition)

13. **No `MCB_VCB` button (corrected 5 Dec 2026).**
   Squishy confirmed it is only the `LAMP_MCB_VCB` lamp (595 bit 4, unchanged). 165 #2 bit 5 stays spare. Line is a lamp only (`LAMP_LINE`); there is no Line button either.

## RIGHT

9. **Right-side door cluster: resolved (30 Nov 2026).**
   Names now match `panels.json`. Firmware mapping: Door Release → `SM_DOOR_RELEASE` (D2), All Release → `SM_ALL_RELEASE` (D3), SDO Release → `SM_SDO_RELEASE` (A0 / D18), Door Close / Interlock → `SM_DOOR_CLOSE` (D4, unchanged). `SM_DOOR_OPEN` is gone; a command using that name returns `ERR UNKNOWN_CONTROL`. The SM_* cluster is the right-side door buttons (names unchanged). Buttons are reported raw; door-hold logic stays on the PC.

10. **Right-side door-cluster lamps: resolved (30 Nov 2026).**
    `LAMP_SM_DOORS_OPEN` is D15; `LAMP_SM_DOOR_CLOSE` is D1 (blue interlock, PC-driven 0..255). Both are off at power-up, on `ALLOFF`, and on the 3 s link timeout. The red lamps in Door Release, All Release and SDO Release are wired through the button contact and have no firmware outputs. D16 and D0 stay unused, held low, and are free to reuse.

11. **Wash and hazard: resolved (30 Nov 2026), hazard lamp added 5 Dec 2026.**
    `HAZARD_BTN` is A1, `WASH_BTN` is A2, both INPUT_PULLUP, active low, reported raw (including after `SYNC`). The PC decides latch/toggle for hazard. If `panels.json` later makes `HAZARD_BTN` a Switch, the wire format is the same (`I HAZARD_BTN 0/1`), so no firmware change. The hazard button is latching and lit: `LAMP_HAZARD` is on **D16** (on/off, off at power-up, on `ALLOFF` and on the 3 s link timeout). D16 was an unused held-low pin before.

14. **`EMERGENCY_STOP`: removed (5 Dec 2026, 0.2.0).**
    It is not on the desk. D14 (the NC contact input) is free and no longer configured. `I EMERGENCY_STOP` is never sent; `L`/`G` with that name returns `ERR UNKNOWN_CONTROL`.

## Names the protocol has that the pin-map does not

| Protocol name | Module | Firmware behaviour |
|---------------|--------|--------------------|
| `LAMP_TPWS_FAULT` | CENTRE | Used for the temp-ISO / fault lamp (reasonable match) |

Door-cluster names now match `panels.json` (`DS_*` on LEFT = left-side doors, `SM_*` on RIGHT = right-side doors). `DS_SDO_RELEASE` is on 165 #2 bit 4 and `SM_SDO_RELEASE` is on A0; those pins were previously spare.

## Hardware the pin-map has that the protocol does not name

- LEFT / RIGHT: no firmware outputs for the red release-button lamps (they are wired through the button contact). 595 #1 bits 1–2 and RIGHT D16/D0 stay unused.
- CENTRE: the notice board light is not fitted. (Anti-icing is now fitted: `ANTI_ICE_BTN` + `LAMP_ANTI_ICE`, item 12.) The black rotary near anti-icing is a dummy.
- LEFT: Line has no button; Couple is not lit and has no guard; red release lamps light only while pressed (contact-wired).
- RIGHT: Uncouple has a mechanical guard only; Wash stays on the desk although it does nothing in the sim.
