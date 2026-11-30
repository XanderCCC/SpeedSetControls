# Class 375 cab firmware

Arduino firmware for the three Pro Micro modules (LEFT, CENTRE, RIGHT). It implements `PROTOCOL.md` v1 from the SpeedSetControls app exactly: ASCII lines at 115200, USB CDC, `ID` / `I` / `PONG` / `ERR` / `LOG` out, `WHO` / `SYNC` / `L` / `G` / `ALLOFF` / `HOME` / `PING` in.

Firmware version: `0.1.0`. Protocol version: `1`.

Pin numbers follow the Google Doc “375 Cab — Pin Map and Parts List”. Control *names* follow `panels.json` / `PROTOCOL.md`, even where those disagree with the real cab. Extra hardware is still wired, held off, and marked with `TODO` in the sketches. See [MISMATCHES.md](MISMATCHES.md).

Do not put these files inside `SpeedSetControls\`. This folder sits beside it, at `D:\Speed Set\Class375\AI\firmware\`.

## Layout

```
firmware/
  libraries/CabCommon/   shared protocol, debounce, 74HC165/595, gauge motion
  LEFT/LEFT.ino
  CENTRE/CENTRE.ino
  RIGHT/RIGHT.ino
  README.md
  MISMATCHES.md
```

`CabCommon` is a local Arduino library, not something you install from Library Manager. There are **no third-party library dependencies**. Gauge motion is a small hand-rolled step/dir driver with acceleration (not AccelStepper).

## Board and flashing

- Board: **Arduino Leonardo** in the IDE, or a SparkFun / clone **Pro Micro 5 V / 16 MHz** (same ATmega32U4).
- The sketches were compiled with `arduino-cli` for `arduino:avr:leonardo`.
- Never open the serial port at **1200 baud** — that reboots a 32u4 into its bootloader.
- The PC app **must assert DTR** when it opens the port, or `Serial` will not send. In a serial monitor, that is usually the default.

### Arduino IDE

1. Install “Arduino AVR Boards” (Leonardo).
2. Copy the `libraries/CabCommon` folder into your Arduino `libraries` folder
   (Documents\Arduino\libraries\CabCommon), **or** leave it next to the sketches
   and add the library path as below.
3. Open `LEFT/LEFT.ino` (then CENTRE, then RIGHT).
4. Tools → Board → Arduino Leonardo (or Pro Micro 5 V if you have the SparkFun package).
5. Select the COM port, click Upload.
6. Repeat for the other two sketches. Each board is a different COM port.

### arduino-cli

From the `firmware` folder (adjust the COM port):

```
arduino-cli compile --fqbn arduino:avr:leonardo --libraries libraries LEFT
arduino-cli upload  --fqbn arduino:avr:leonardo --libraries libraries -p COM5 LEFT
```

Same for `CENTRE` and `RIGHT`.

A Pro Micro that has no bootloader, or is stuck, is recovered the usual way: reset twice quickly and upload during the 8-second window.

## Serial monitor tests

Settings: **115200 8N1**, newline (`\n`), DTR on. You should see `ID` as soon as the port opens:

```
ID LEFT 0.1.0 1
```

(or `CENTRE` / `RIGHT`). Then try:

```
WHO
# expect: ID LEFT 0.1.0 1

PING
# expect: PONG

SYNC
# expect one I line per input, for example:
# I MASTER_KEY 0
# I REVERSER 0
# I HANDLE 512
# ...

L LAMP_MCB_VCB 255
L LAMP_MCB_VCB 0
L LED_NOTCH_1 255
# expect: ERR UNKNOWN_CONTROL LED_NOTCH_1
L LAMP_DS_DOORS_OPEN 255
L LAMP_DS_DOOR_CLOSE 255
L DOOR_OPEN_R 1
# expect: ERR UNKNOWN_CONTROL DOOR_OPEN_R
L LAMP_LINE 1
ALLOFF

# CENTRE only:
G GAUGE_SPEEDO 0
G GAUGE_SPEEDO 500
G GAUGE_SPEEDO 1000
HOME
G GAUGE_SPEEDO 1500
# expect: ERR RANGE GAUGE_SPEEDO 1500

L SUNFLOWER 1
# on LEFT that is valid; on CENTRE/RIGHT expect:
# ERR UNKNOWN_CONTROL SUNFLOWER

FOO
# expect: ERR BAD_CMD FOO

G
# expect: ERR BAD_ARG G

# Lines starting with # are ignored. Empty lines are ignored.
```

Buttons should emit `I NAME 1` on press and `I NAME 0` on release (10 ms debounce, change-only). The PBC handle reports a raw 0..1023 value only when it moves by at least 3 counts, at most 50 lines/s.

Fail-safe: if the module hears no line at all for 3 s it turns every lamp off, sends gauges to 0 (CENTRE), logs a `LOG fail-safe: ...` line, and ignores further `L` / `G` until the next `WHO`.

## Wiring / pin tables

Inputs are **active-low**: 74HC165 or Pro Micro pull-ups, switch closes to GND, unless noted. The emergency mushroom is the exception (see RIGHT).

Do not power lamps or steppers from a Pro Micro 5 V pin. Common ground between the USB hub, the three boards, the VID6606 and the lamp rail.

### LEFT — Pro Micro pins

| Pin | Function |
|-----|----------|
| D2 | 74HC165 PL (shared, active low) |
| D3 | 74HC165 CP |
| D4 | 74HC165 Q7 (chip 1 then chip 2) |
| D5 | 74HC595 SER |
| D6 | 74HC595 SRCLK |
| D7 | 74HC595 RCLK |
| D8 | 74HC595 OE (held low, outputs enabled) |
| A0 | PBC analogue pot (5 V — wiper — GND) |

74HC165 CE tied to GND. Chip 1 Q7' to chip 2 DS. One 74HC595 driving one ULN2803A. LEDs sunk by the ULN, series resistors from the 5 V lamp rail.

#### LEFT inputs (165)

| 165 | Physical | Protocol name | Notes |
|-----|----------|---------------|-------|
| #1 bit 0 | Cab light | `CAB_LIGHT` | Momentary button |
| #1 bit 1 | Depot whistle | `WHISTLE` | |
| #1 bit 2 | Couple | `COUPLE` | |
| #1 bit 3 | Door release (DS) | `DS_DOOR_RELEASE` | Left-side doors |
| #1 bit 4 | All release (DS) | `DS_ALL_RELEASE` | |
| #1 bit 5 | Door close / interlock (DS) | `DS_DOOR_CLOSE` | |
| #1 bit 6 | Master key | `MASTER_KEY` | |
| #1 bit 7 | Brake hold | `BRAKE_HOLD` | |
| #2 bits 0–3 | Reverser OFF / F / N / R | `REVERSER` 0/1/2/3 | One-hot; mid-turn ignored |
| #2 bit 4 | SDO release (DS) | `DS_SDO_RELEASE` | First spare 165 bit |
| #2 bits 5–7 | Spare | — | |

The DS_* cluster is the left-side door buttons (names unchanged). `DOOR_OPEN_L`, `DOOR_CLOSE_L`, `DOOR_OPEN_R` and `DOOR_CLOSE_R` have been removed; a command using those names returns `ERR UNKNOWN_CONTROL`.

#### LEFT outputs (595 + ULN)

| 595 | Physical | Protocol name |
|-----|----------|---------------|
| #1 bit 0 | Doors-open lamp (DS) | `LAMP_DS_DOORS_OPEN` |
| #1 bit 1 | — | unused | Red Door/All/SDO Release lamps are wired through the button contact (backlight while pressed); no firmware output |
| #1 bit 2 | — | unused | Same as bit 1 |
| #1 bit 3 | Door-close / interlock LED (blue) | `LAMP_DS_DOOR_CLOSE` | PC-driven 0..255 |
| #1 bit 4 | MCB/VCB | `LAMP_MCB_VCB` |
| #1 bit 5 | Line light | `LAMP_LINE` |
| #1 bit 6 | AWS sunflower | `SUNFLOWER` |
| #1 bit 7 | Spare | unused |

There are no notch LEDs: the PBC markings are printed. Real-cab notches are B4 (emergency), B3, B2, B1, off, P1–P4; firmware still reports the handle as raw 0..1023. LEFT needs only one 74HC595 and one ULN2803A.

The three red door-release buttons (Door Release, All Release, SDO Release) have lamps wired through the button contact, so they light only while that button is pressed and need no firmware output. The blue Door Close / Interlock lamp (`LAMP_DS_DOOR_CLOSE`) is a normal PC-driven 0..255 output.

Lamps are on/off: any `L` value 1–255 is on, 0 is off. Individual PWM is not available through the 595.

### CENTRE — Pro Micro pins

| Pin | Function |
|-----|----------|
| D2 | 74HC165 PL |
| D3 | 74HC165 CP |
| D4 | 74HC165 Q7 |
| D5 | 74HC595 SER |
| D6 | 74HC595 SRCLK |
| D7 | 74HC595 RCLK |
| D8 | 74HC595 OE (held low) |
| D9 | VID6606 f(scx) A — speedo step |
| D10 | VID6606 CW/CCW A — speedo dir |
| D14 | Brake gauge (MR/BC dial) light — `LAMP_BRAKE_GAUGE` (on/off only; D14 has no hardware PWM) |
| D15 | Spare |
| A0 | Spare |
| D16 | VID6606 f(scx) C — main reservoir step |
| A1 | VID6606 CW/CCW C — main reservoir dir |
| A2 | VID6606 f(scx) D — brake cylinder step |
| A3 | VID6606 CW/CCW D — brake cylinder dir |
| D0 / D1 | Spare (or VID6606 RESET if not strapped to 5 V) |

VID6606 RESET should be held at 5 V after boot (strap, or later a spare pin). Default hookup is direct step/dir, not the PoStep three-wire bus.

X27.168 travel is treated as 315° × 12 microsteps = 3780 steps for `G … 0..1000`. Homing at boot and on `HOME` sweeps 4200 steps into the zero stop, then position 0. Motion is non-blocking with acceleration (max 400 steps/s, 2000 steps/s²). If a needle runs the wrong way, set `invertDir` in `CabGaugeBank::begin` or swap the dir sense in `CENTRE.ino`. If it stops short or overshoots the face, change `CAB_GAUGE_STEPS`.

#### CENTRE inputs (165)

| 165 bit | Physical | Protocol name | Notes |
|---------|----------|---------------|-------|
| 0 | DRA plunger | `DRA` | |
| 1 | Sand | `SAND` | |
| 2 | Train fault ACK | `FAULT_ACK` | |
| 3 | Speed-set down | `SPEEDSET_SW` 0 | Selector: 0=DOWN, 1=OFF, 2=UP |
| 4 | Speed-set up | `SPEEDSET_SW` 2 | Centred (neither bit) = 1 |
| 5 | Speed-set button | `SPEEDSET_BTN` | |
| 6 | AWS reset | `AWS_RESET` | |
| 7 | Train stop override | `TSO` | |

`TPWS_ACK` and `TPWS_OVERRIDE` have been removed; a command using those names returns `ERR UNKNOWN_CONTROL`. `TPWS_ACK` never had a 165 bit, so no input was freed.

#### CENTRE outputs

| Channel | Physical | Protocol name |
|---------|----------|---------------|
| 595 bit 0 | DRA lamp | `LAMP_DRA` |
| 595 bit 1 | Sand lamp | `LAMP_SAND` |
| 595 bit 2 | Fault ACK lamp | `LAMP_FAULT_ACK` |
| 595 bit 3 | Speedometer light | `LAMP_SPEEDO` |
| 595 bit 4 | TPWS brake demand (red) | `LAMP_TPWS_BRAKE` |
| 595 bit 5 | TPWS temp ISO / fault (amber) | `LAMP_TPWS_FAULT` |
| 595 bit 6 | TSO lamp | `LAMP_TSO` |
| 595 bit 7 | Safety systems isolated | `LAMP_SAFETY_ISO` |
| VID6606 A | Speedo needle | `GAUGE_SPEEDO` |
| VID6606 B | Not used: the speed-set bug is fixed in place | none |
| VID6606 C | Main reservoir | `GAUGE_MR` |
| VID6606 D | Brake cylinder | `GAUGE_BC` |

### RIGHT — Pro Micro pins (direct)

| Pin | Physical | Protocol name | Notes |
|-----|----------|---------------|-------|
| D2 in | Door release (SM) | `SM_DOOR_RELEASE` | Right-side doors |
| D3 in | All release (SM) | `SM_ALL_RELEASE` | |
| A0 in | SDO release (SM) | `SM_SDO_RELEASE` | Spare pin A0 (D18), INPUT_PULLUP |
| D4 in | Door close / interlock (SM) | `SM_DOOR_CLOSE` | |
| D5 in | Uncouple | `UNCOUPLE` | |
| D6 in | Horn high (UP) | `HORN` 1 | 0 = centre, 2 = down (D7) |
| D7 in | Horn low (DOWN) | `HORN` 2 | |
| D8 in | Wiper FAST | `WIPER` 3 | |
| D9 in | Wiper SLOW | `WIPER` 2 | |
| D10 in | Wiper INTERMITTENT | `WIPER` 1 | 0 = all open (OFF) |
| A1 in | Hazard lights | `HAZARD_BTN` | INPUT_PULLUP, active low; raw button, PC decides latch/toggle |
| A2 in | Wash | `WASH_BTN` | INPUT_PULLUP, active low; momentary |
| D14 in | Emergency stop | `EMERGENCY_STOP` | NC contact to GND, pull-up. HIGH = pressed or broken wire = 1 |
| D15 out | Doors-open lamp (SM) | `LAMP_SM_DOORS_OPEN` | Off at power-up, on `ALLOFF` and on the 3 s link timeout |
| D16 out | — | unused | Red release lamps are contact-wired; pin held low and free to reuse |
| D0 out | — | unused | Same as D16 |
| D1 out | Door-close / interlock LED (SM, blue) | `LAMP_SM_DOOR_CLOSE` | PC-driven 0..255; off at power-up, on `ALLOFF` and on the 3 s link timeout |

The SM_* cluster is the right-side door buttons (names unchanged). As on LEFT, the three red release-button lamps are wired through the button contact (backlight while pressed) and have no firmware outputs. The blue Door Close / Interlock lamp stays a normal PC-driven output.

Direct lamp pins are logic-level only. Use series resistors and keep current low, or add a ULN2803A if the 22 mm caps need more than a few milliamps.

## Spare I/O (after 30 Nov extras)

| Module | Spare inputs | Spare outputs | Notes |
|--------|--------------|---------------|-------|
| LEFT | 165 #2 bits 5–7 (3 bits). MCU: D9, D10, D14, D15, D16, A1, A2, A3, and D0/D1 (RX/TX; usable but better left alone) | 595 #1 bit 7. Bits 1–2 unused (red release backlights are contact-wired) | Plenty of room if another 165/595 is added |
| CENTRE | No spare 165 bits (all 8 used). MCU: D15, A0, and D0/D1 | 595 fully used. VID6606 channel B unused | `LAMP_SPEEDO` is 595 bit 3; `LAMP_BRAKE_GAUGE` is D14 (on/off, no PWM). Separate lamps, not merged |
| RIGHT | A3 only | D16 and D0 unused, held low (red release backlights are contact-wired) | Tightest module |

Anti-icing and the notice board light are not fitted.

## Compile sizes (30 Nov 2026, `arduino:avr:leonardo`)

| Sketch | Flash | SRAM globals |
|--------|-------|----------------|
| LEFT | 8260 / 28672 (28%) | 393 / 2560 (15%) |
| CENTRE | 9090 / 28672 (31%) | 416 / 2560 (16%) |
| RIGHT | 7682 / 28672 (26%) | 383 / 2560 (14%) |

Warnings from the Arduino AVR core `new.cpp` only; the sketches themselves compiled clean.
