# Notes from the Armstrong Powerhouse APC375EP manual (2 Dec 2026)

Source: https://armstrongpowerhouse.com/free_download/manuals/APC375EP_Manual.pdf (page numbers below). This is the **Classic add-on's** behaviour, not the real cab: where Brad or the user says the real train differs, they win. Read by a summarising tool, so quotes are short and worth a second look in the PDF before anything depends on them.

## Facts that bear on the desk

| Topic | What the manual says | Use |
|---|---|---|
| Line lamp (p.23, 27, 31) | Lights after "Pan Up" (AC) or "Shoes Down" (DC) is held; goes out when "Pan Down" is held. The front roof light only lights when the line light is on. | Fits the user's rule (power from shoe or panto through to available). Good Classic test: watch `LineLight` while raising and lowering the pan. |
| Safety systems isolated lamp (p.31) | Lights when the DVD is disabled. | Matches the user's rule (DSD/DVD isolated). |
| Train fault acknowledge (p.31) | Button lights and an alarm sounds when keying on. | Lamp is lit at power-up until acknowledged: fits "lit while a fault is active". |
| Traction sand (p.22) | Button lights on wheelslip. Sand applies for 10 s at most; also applied automatically on wheelslide. | `LAMP_SAND` is a wheelslip lamp, not just "sand applied". |
| Brake hold (p.8, 31) | "Equivalent of step 1 brake." Works up to 6 mph. Key Numpad Plus. | Brad says 3 mph on the real 375; the AP model allows 6. Per-variant setting still to do. |
| Door interlock lamp (p.20) | "Once the door interlock light illuminates, you may depart." Doors open lamps light for the relevant side. | Matches the interlock rule. |
| Couple (p.24) | Hold the Couple button for 5 seconds. | The desk button just reports press and release. |
| Speed set (p.24) | The AP has one: red pointer on the speedometer's outer edge, steps of 3 mph then 5 mph up to 100. The controls sit under the brake cylinder gauge. | Removed from the 375 desk. Useful for a 377 profile later. |
| Dial lights (p.15) | Switched from the MITRAC settings screen as "Instrument illumination". | A sim control for the dial lights may sit behind that screen. |
| Main reservoir (p.27) | Brake release is only available once the main reservoir reaches **6.5 bar**. Cold start waits about 3 minutes for the auxiliary compressor first. | Useful numbers for the simulated main reservoir (build-up from low, 6.5 bar threshold). |
| Not mentioned | MCB/ADD lamp, TPWS brake demand and fault lamps, TSO, AWS sunflower, SDO and all-release buttons, warning horn, washer, anti-icing, hazards, gauge ranges. | Still unknown from this source. |

## Cold start (p.27)

1. Hold Aux On for 7 s. 2. Speedometer self-test. 3. Master key in (Shift+W). 4. Reverser to Neutral (S). 5. Acknowledge the AWS self-test (Q). 6. Hold AC or DC system select until it lights. 7. Wait about 3 minutes for the auxiliary compressor. 8. Hold Pan Up (AC) or Shoes Down (DC) until the line light comes on. 9. Wait for the main reservoir to reach 6.5 bar; brake release is then available.

No shutdown procedure is given. Moving the reverser to Off starts GSM-R deregistration (p.19) and, with the tail lights on Auto, turns them off (p.31).

## Keyboard controls (p.8)

| Key | Control |
|---|---|
| I / Delete | AC / DC system select |
| Z / Ctrl+Z | Aux on / off |
| Numpad Plus | Brake hold |
| L | Cab light |
| E | Deadman's pedal (DVD reset) |
| N | Depot whistle |
| R | Door close |
| U / O | Door release left / right |
| T (with U or O) | Open doors; T alone under guard operation |
| Y | DRA on/off |
| C | Driver to guard bell |
| Ctrl+D | DVD on/off |
| H / Shift+H | Headlight switch |
| K / Shift+K | Tail lights switch |
| Shift+W | Master key in/out |
| P / Shift+P | Pan up / down |
| End / Page Down | Shoes down / up |
| Ctrl+R | Passenger door operation toggle (DOO/GO) |
| Ctrl+. , . , , | Speed set button, adjust up, down |
| V / Shift+V | Wiper switch |
| Q | AWS acknowledge |
| S | Reverser to Neutral |
| F7 / F8 | Destination display down / up |
| Ctrl+Numpad Enter | Visual aids on/off |

No key is listed for hazards, wash or anti-icing.
