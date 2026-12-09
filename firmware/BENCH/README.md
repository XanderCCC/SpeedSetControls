# BENCH: round-1 breadboard sketch (3 Dec 2026, updated 5 Dec 2026)

One Pro Micro, one 74HC595 with LEDs, push buttons straight to pins, one pot. No 74HC165, no ULN2803A, no gauge stepper (all round 2). Speaks PROTOCOL.md v1 with the same wire names and the same 595 bit numbers as the real modules, so SpeedSetControls treats it as a real panel.

Firmware version string in the ID line: `0.3.2-bench` (9 Dec 2026, all modes). **0.3.2:** the four driving inputs moved from LEFT to the new PBC module, so LEFT mode no longer sends `BRAKE_HOLD`, `REVERSER`, `MASTER_KEY` or `HANDLE` (its pot is now a `LOG POT n` debug line, like CENTRE mode), and there is a new third mode `-DBENCH_AS_PBC=1` (`PBC-0.3.2-bench.hex`): `ID PBC 0.3.2-bench 1`, the pot on A0 is `HANDLE`, D2 button = `BRAKE_HOLD`, D15 button steps `REVERSER` OFF>F>N>R, A1 button flips `MASTER_KEY`. No lamps; the 595 is not needed. Earlier note, 0.3.0-bench (5 Dec 2026). Changes from 0.2.1: in CENTRE mode the D14 button is now `ANTI_ICE_BTN` (was `WHISTLE`, which the app drops from a CENTRE ID), and a ninth LED on **D3** is `LAMP_ANTI_ICE`. There is no `MCB_VCB` button (lamp only on the real LEFT).

## Which module it pretends to be

Edit the top of `BENCH.ino` (`#define BENCH_AS_LEFT 0`), or use the ready-made hex files:

| | `BENCH_AS_LEFT 0` (default, `BENCH_CENTRE.hex`) | `BENCH_AS_LEFT 1` (`BENCH_LEFT.hex`) |
|---|---|---|
| ID line | `ID CENTRE 0.3.2-bench 1` | `ID LEFT 0.3.2-bench 1` |
| Pot (A0) | Debug only: `LOG POT n` lines (CENTRE has no analogue input, the app would reject `I HANDLE`) | The real `HANDLE`, raw 0..1023, same filter as LEFT.ino |
| Gauges | `G GAUGE_SPEEDO/MR/BC` accepted, nothing moves | `G` gives `ERR UNKNOWN_CONTROL` (LEFT has none) |

## Breadboard wiring

Buttons: one leg to the Pro Micro pin, the other leg to GND. **No resistors needed** (internal pull-up, pressed = pin low). A jumper wire touched to GND works as a button if the kit runs short. Wire them in the order listed; leave the later ones off if you run out.

### CENTRE mode (default)

| Pro Micro pin | Component | Protocol name |
|---|---|---|
| D2 | button | `SAND` |
| D4 | button | `AWS_RESET` |
| D9 | button | `TSO` |
| D10 | button (each press flips it, stands in for the latching plunger) | `DRA` |
| D14 | button | `ANTI_ICE_BTN` (1 while pressed; the app times the ~2 s hold) |
| D3 | **LED + 1k to GND** (active high, own pin, not on the 595) | `LAMP_ANTI_ICE` (on/off) |
| A0 | pot wiper (outer legs to VCC and GND) | `LOG POT n` |
| D15, D16 | spare | |

The desk has no speed set, and fault acknowledge is a lamp only (`LAMP_FAULT_ACK` on Q2), so `SPEEDSET_SW`, `SPEEDSET_BTN` and the `FAULT_ACK` button are gone.

**Anti-icing:** `ANTI_ICE_BTN` is a CENTRE control in the app, so the app accepts it from a CENTRE ID. The firmware reports plain press/release; the PC works out the ~2 s hold and sends `L LAMP_ANTI_ICE 255` / `0`, which lights the D3 LED. The D14 button is the same physical button as `WHISTLE` in LEFT mode (it was the whistle in 0.2.1). At power-up the D3 LED lights briefly after the eight 595 LEDs.

### LEFT mode (`BENCH_AS_LEFT 1`)

| Pro Micro pin | Component | Protocol name |
|---|---|---|
| D3 | button | `DS_DOOR_RELEASE` |
| D4 | button | `DS_ALL_RELEASE` |
| D9 | button | `DS_SDO_RELEASE` |
| D10 | button | `DS_DOOR_CLOSE` |
| D16 | button | `CAB_LIGHT` |
| D14 | button | `WHISTLE` (same D14 button as `ANTI_ICE_BTN` in CENTRE mode) |
| A2 | button | `COUPLE` |
| A0 | pot wiper | `LOG POT n` (debug only; `HANDLE` is on PBC now) |

### PBC mode (`BENCH_AS_PBC 1`)

| Pro Micro pin | Component | Protocol name |
|---|---|---|
| D2 | button | `BRAKE_HOLD` |
| D15 | button (each press steps OFF > F > N > R > OFF) | `REVERSER` 0..3 |
| A1 | button (each press flips it) | `MASTER_KEY` |
| A0 | pot wiper | `HANDLE` raw 0..1023 |

### 74HC595 and LEDs (same in both modes, same pins as the real CENTRE / LEFT)

| Pro Micro | 74HC595 pin |
|---|---|
| D5 | 14 (DS / SER) |
| D6 | 11 (SH_CP / SRCLK) |
| D7 | 12 (ST_CP / RCLK) |
| D8 | 13 (OE, active low: the sketch holds it low) |
| 5 V (VCC) | 16 (VCC) and 10 (MR, must be high) |
| GND | 8 (GND) |

Pin 9 (Q7') is not used. Put a 0.1 uF cap across 595 pins 16 and 8.

Each LED: 595 output pin, then a resistor, then the LED anode; LED cathode to GND (the 595 sources the current). Use **470 ohm** (or 330 ohm at the lowest): the self-test lights all eight at once and the 595 should stay under about 70 mA in total. 220 ohm on all eight is too much.

| 595 output (pin) | CENTRE mode lamp | LEFT mode lamp |
|---|---|---|
| Q0 (15) | `LAMP_DRA` | `LAMP_DS_DOORS_OPEN` |
| Q1 (1) | `LAMP_SAND` | (unused) |
| Q2 (2) | `LAMP_FAULT_ACK` | (unused) |
| Q3 (3) | `LAMP_SPEEDO` | `LAMP_DS_DOOR_CLOSE` |
| Q4 (4) | `LAMP_TPWS_BRAKE` | `LAMP_MCB_VCB` |
| Q5 (5) | `LAMP_TPWS_FAULT` | `LAMP_LINE` |
| Q6 (6) | `LAMP_TSO` | `SUNFLOWER` |
| Q7 (7) | `LAMP_SAFETY_ISO` | (unused) |

`LAMP_BRAKE_GAUGE` is D14 on the real CENTRE. On the bench D14 is a button, so the sketch accepts `L LAMP_BRAKE_GAUGE n` and does nothing.

`LAMP_ANTI_ICE` is D15 on the real CENTRE; on the bench it uses **D3** (spare in CENTRE mode, and on the same side of the Pro Micro as the 595 control wires). Wire it as: D3 → 1k resistor → LED long leg; LED short leg → GND. It is only compiled in CENTRE mode (in LEFT mode D3 is the `DS_DOOR_RELEASE` button).

At power-up the LEDs chase Q0..Q7 once (about 0.6 s) so you can check the wiring. Set `BENCH_BOOT_CHASE 0` to remove it.

## Flashing

Pro Micro 5 V / 16 MHz = ATmega32U4 = **Arduino Leonardo** in the IDE.

1. Copy `firmware\libraries\CabCommon` into `Documents\Arduino\libraries\` (as for the other sketches).
2. Open `firmware\BENCH\BENCH.ino`, Tools > Board > Arduino Leonardo, pick the COM port, Upload.

Command line (adjust COM port; CENTRE mode shown, add `--build-property compiler.cpp.extra_flags=-DBENCH_AS_LEFT=1` for LEFT; do not use `build.extra_flags`, it drops the USB flags and the build fails):

```
arduino-cli compile --fqbn arduino:avr:leonardo --libraries libraries BENCH
arduino-cli upload  --fqbn arduino:avr:leonardo --libraries libraries -p COM5 BENCH
```

No IDE: `BENCH_CENTRE.hex` and `BENCH_LEFT.hex` are compiled without the bootloader, so flash them with avrdude (`-p atmega32u4 -c avr109 -P COM5 -b 57600 -U flash:w:BENCH_CENTRE.hex:i`) after double-tapping reset to enter the bootloader.

## Check it (serial monitor, 115200, newline, DTR on)

```
WHO       -> ID CENTRE 0.3.2-bench 1
SYNC      -> one I line per input (all 5 in CENTRE mode, 7 in LEFT mode, 3 + HANDLE in PBC mode)
PING      -> PONG
L LAMP_SAND 255 / L LAMP_SAND 0      (LED Q1)
L LAMP_ANTI_ICE 255 / 0              (the D3 LED, CENTRE mode)
G GAUGE_SPEEDO 500                   (silent, accepted)
L LED_NOTCH_1 255                    -> ERR UNKNOWN_CONTROL LED_NOTCH_1
ALLOFF
```

Press a button: `I SAND 1`, release: `I SAND 0`. Turn the pot (CENTRE mode): `LOG POT 512` and so on, only when it moves by 8 or more counts, at most 10 per second. In SpeedSetControls the `LOG` lines appear in the debug window and the log file.

Stop sending anything for 3 s: lamps go off, `LOG fail-safe: ...`, and `L` is ignored until the next `WHO` (normal protocol rule).

## What carries over to round 2

The 595 wiring and bit numbers are identical to CENTRE.ino / LEFT.ino. Round 2 swaps the direct button pins for the 74HC165 on D2..D4 and runs the real `CENTRE.ino`. Nothing in the app changes. On the real CENTRE `ANTI_ICE_BTN` moves to 165 bit 2 and `LAMP_ANTI_ICE` to D15.
