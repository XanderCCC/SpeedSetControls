# Settings and the power button

Everything below is saved in `settings.json` beside the exe. Delete that file, or use **Restore all defaults**, to start over.

## Starting up

Nothing to set. When the app opens the desk turns on (panels open, self-test runs) and the app connects to the sim by itself, finding the running sim by itself (Train Simulator Classic or Train Sim World; the main window's Simulator box is Automatic by default, and Test sim appears there only in Developer mode). It reconnects if the sim closes or you change train. The power button turns the desk off and on; **Connect sim** disconnects the sim (it then stays disconnected until you press it again).

## Three levels

- **Normal** (default): the driver view, Settings, and the Firmware tab for flashing the 375 firmware.
- **Developer** (tick *Developer mode* in Settings > General, anyone can): live values, the log, Test page, Run self-test and Reload mapping.
- **Engineer** (tick Developer mode, then enter the engineer code in the box that appears; Lock puts it back): everything else: Dump controllers, Full TSW dump, Record changes, the Debug window, Simulate plugging panels, the Panels box (USB panels, Emulator or None) and Show emulator, the Test sim in the Simulator box, and the Firmware tab's Advanced options (DEV builds, your own `.hex`, the avrdude choice). The code only keeps clutter away from ordinary users; the source is public, so it is not a secret.

## Tray icons

One icon sits by the clock while the app runs: a **speedometer** badge for the desk (green = on, red = off) with a **dot in the corner** for the sim (green = connected, red = not). Hover for both in words. Right-click it for: Show window, Turn the desk on/off, Connect/Disconnect sim, Exit. Double-click shows the window. Minimising keeps the normal taskbar button too, and the window's X still does the safe shutdown.

## Power button (top left of the main window)

- **Red**: the desk is off. Press it to start the desk: the panels open and the self-test runs. This does not connect to the sim; that connects by itself (see below).
- **Green**: the desk is running. Press it for a safe shutdown: every lamp goes off, the gauge needles ease down to zero over about 1.5 seconds, the app waits a moment for the panels to act, then closes the panels. The sim connection is left as it is.
- **Amber**: busy (connecting or shutting down).
- Settings > General > **Close the app after a safe shutdown** closes the window once the shutdown has finished.

## Panel boxes (under the status text)

Four small boxes show which units are connected: LEFT, CENTRE and RIGHT in a row, with PBC (the handle, reverser, master key and brake hold unit) underneath LEFT: green when online, grey when not (all grey while the desk is off). Hover one for its port and firmware version. A panel running a test-bench (DEV) build shows DEV in amber instead of its name.

## Settings window (Settings button)

| Tab | What is on it |
|---|---|
| General | Start with Windows (published exe only), Start minimised, Close the app after the desk shuts down, Developer mode, Restore all defaults. There are no connection switches: see below. |
| Simulator | TSW address and API key file, RailDriver DLL path (blank = what the mapping file says), mapping choice (Automatic, or a specific `sim-mapping*.json`). Applies at the next Connect. |
| Panels and lights | Panel self-test, door hold time, dial lights (follow the sim, or a manual switch), lamp brightness, and a live panel and port status. |
| Calibration | Power/brake handle: learn each of the nine notches from the real handle, reverse, dead band. Gauge needles: zero and full-scale positions per gauge. |
| Realism | All off by default: brake gauge needle weight (apply and release times); Brake hold only at low speed (limit in mph, 3 on the real 375, 6 on the Armstrong model); simulated main reservoir (used only when the sim reports none); speedo waver and junction jitter. |
| Logs | Log folder (the app keeps the 20 newest log files), open the logs folder. |
| Firmware | Flash a panel's Arduino (see below). The Advanced button (DEV builds, your own file, avrdude) needs the engineer code. |

### Firmware tab

**Firmware list:** Check GitHub lists the 375 firmware (`.hex` files) attached to the project's releases: panel, type, release and date.
Click one to choose it. Nothing is downloaded until you press Flash firmware; the file then goes into a temporary folder and is
deleted again as soon as the flash ends. Only github.com files named `*.hex` are accepted, and each download is checked for size
and for looking like an Intel hex file.

**Advanced...** opens the developer options: the DEV (bench and test) builds, each shown as `DEV <code name>` (the code name is the
text after `bench` in the file name, e.g. `LEFT-0.3.1-bench-pot.hex`); your own `.hex` file; and the avrdude.exe / Arduino IDE
choice.

Pick the panel's normal COM port (the list shows which panel and firmware is online on each), a `.hex` file, and avrdude.exe
(blank = the newest one in the Arduino IDE's `%LOCALAPPDATA%\Arduino15\packages\arduino\tools\avrdude`). Flash firmware asks
for confirmation, warning first if the file is a bench build over real firmware (or the reverse) or is named for a different panel.

The flash follows Grok's `flash.ps1`: close the app's link to that port and pause the COM-port scan; touch the port at 1200 baud
(the only place the app ever uses that speed) so the board reboots into its bootloader, which appears as a new port; run avrdude
(`-p atmega32u4 -c avr109 -b 57600`), retrying for 9 s while the port is still busy; wait for the panel to return; send `WHO` and
show the `ID` reply. The scan resumes afterwards and the panel reconnects by itself. The Settings window can't be closed mid-flash.

The window position and size are remembered too.

## Notes

- **Panels are found by name, not by port.** Each unit reports LEFT, CENTRE, RIGHT or PBC, so there is nothing to assign. (In Developer mode, Settings > General has an **Ignored COM ports** box, for example `COM1, COM2`, so the app never opens or probes those ports. The settings file also has `AllowedPorts`, which is not shown in the window.)
- **Handle calibration.** Move the handle to a notch, press Learn, repeat for all nine (E, B3, B2, B1, Off, P1 to P4). Once all nine are set the handle snaps to the nearest learned notch and sends that notch's sim value from the mapping file. Fewer than nine means the straight-line curve is still used. Reverse only affects the straight line; learned notches already include the direction.
- **Gauge needles.** Use the sliders on the Test page (Developer mode) to find the 0 to 1000 position where each needle sits on its printed zero and full-scale mark, then type them in. The sim's values are spread across exactly that span.
- **Park at zero.** Disconnecting always sends lamps off and gauges to zero, so there is no setting for it.
- **Panel timeout.** Fixed at 3 seconds, matching the firmware's own watchdog. There is no setting for it.
