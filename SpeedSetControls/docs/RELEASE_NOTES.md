# SpeedSetControls 0.1.0 beta 1

First beta of the Class 375 cab desk app. Windows 10 or 11, 64-bit. No .NET install needed.

**Install:** unzip the whole folder anywhere and run `SpeedSetControls.exe`. Keep the folder together: the sim mapping
files (`sim-mapping*.json`) sit beside the exe. Settings and logs are saved beside it too.

**What works:**
- Three-panel desk (LEFT, CENTRE, RIGHT) over USB serial, or the built-in panel emulator when no panels are plugged in.
- Train Simulator Classic (Armstrong Powerhouse 375) through the RailDriver DLL, and Train Sim World through its HTTP API.
- Settings, handle and gauge calibration, power button and safe shutdown, developer tools (recorder, dumps, test page).
- Optional Realism features (all off by default): brake hold limit, simulated main reservoir, speedo waver, gauge weight.

**Known limits (beta):**
- No real panels have been connected yet; everything has been tried with the emulator and the sims.
- Train Sim World mappings for the doors, DRA lamp, interlock and safety lamps are unproven.
- Door Close buttons close both sides.

See `CHANGELOG.md` in the zip for the full list of recent changes. Reports and recordings from the desk are very welcome.
