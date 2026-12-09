// Class 375 cab: round-1 BENCH sketch (one Pro Micro on a breadboard).
// Arduino Pro Micro / Leonardo (ATmega32U4), PROTOCOL.md v1.
//
// Musk step 2 (delete): no 74HC165, no ULN2803A, no gauge stepper. Buttons go
// straight to Pro Micro pins (INPUT_PULLUP, other leg to GND, no resistors
// needed). One 74HC595 drives the LEDs through a resistor each. One pot.
//
// It speaks exactly the same protocol as CENTRE.ino / LEFT.ino and uses the
// same wire names and the same 595 bit numbers, so SpeedSetControls cannot
// tell it from the real module, and the lamp wiring carries over to round 2.
//
// Pick which module the board pretends to be (default CENTRE):
//   BENCH_AS_LEFT 0  ->  ID CENTRE. Pot is NOT a protocol input (CENTRE has no
//                        analogue input); its reading is printed as "LOG POT n"
//                        so you can note rough notch values in the debug window.
//   BENCH_AS_LEFT 1  ->  ID LEFT. Pot is the real HANDLE input (raw 0..1023).
// Edit the line below, or pass -DBENCH_AS_LEFT=1 to the compiler.
//
// 0.3.0 (5 Dec 2026): follows the agreed controls list. CENTRE mode: D14 is now
// ANTI_ICE_BTN (was WHISTLE, which the app drops from a CENTRE ID), and D3 drives
// LAMP_ANTI_ICE (own LED + 1k to GND). There is no MCB_VCB button.

#ifndef BENCH_AS_LEFT
#define BENCH_AS_LEFT 0
#endif
// 0.3.2-bench (9 Dec 2026): the four driving inputs moved from LEFT to the new PBC
// module, so LEFT mode no longer has BRAKE_HOLD / REVERSER / MASTER_KEY / HANDLE
// (its pot is now a "LOG POT n" debug line, like CENTRE mode). New third mode:
//   BENCH_AS_PBC 1   ->  ID PBC. Pot = HANDLE, three buttons stand in for the
//                        key switch, brake hold and reverser. No lamps. The
//                        595 is not needed (leave it off). Same pins as the old
//                        LEFT mode for those four. Pass -DBENCH_AS_PBC=1.
// PBC mode reuses the LEFT code paths below (BENCH_AS_LEFT is set to 1 for it).
#ifndef BENCH_AS_PBC
#define BENCH_AS_PBC 0
#endif
#if BENCH_AS_PBC
#undef BENCH_AS_LEFT
#define BENCH_AS_LEFT 1
#endif

// Short LED chase at power-up so you can check the 595 wiring (0 = off).
#ifndef BENCH_BOOT_CHASE
#define BENCH_BOOT_CHASE 1
#endif

static const char kFwVersion[] = "0.3.2-bench";  // shown in the ID line (all bench modes)

#include <CabProtocol.h>
#include <CabShift.h>
#include <CabDebounce.h>
#include <avr/pgmspace.h>

#if BENCH_AS_PBC
static const char *const kModuleName = "PBC";
#elif BENCH_AS_LEFT
static const char *const kModuleName = "LEFT";
#else
static const char *const kModuleName = "CENTRE";
#endif

// 74HC595: same pins as the real CENTRE / LEFT modules.
static const uint8_t PIN_595_SER   = 5;
static const uint8_t PIN_595_SRCLK = 6;
static const uint8_t PIN_595_RCLK  = 7;
static const uint8_t PIN_595_OE    = 8;   // held low = outputs enabled
static const uint8_t PIN_POT       = A0;
#if !BENCH_AS_LEFT
// CENTRE mode only: anti-icing lamp on its own pin (LED + 1k to GND, active high).
// In LEFT mode D3 is the DS_DOOR_RELEASE button, so this is not compiled there.
static const uint8_t PIN_LAMP_ANTI_ICE = 3;
#endif

// ---------------------------------------------------------------- inputs ---
enum : uint8_t {
  M_MOMENTARY,  // reports 1 while pressed
  M_TOGGLE,     // a push button standing in for a latching switch: each press flips it
  M_REV_CYCLE   // a push button standing in for the reverser: OFF > F > N > R > OFF
};

struct BenchIn {
  uint8_t pin;
  uint8_t mode;
  const char *name;  // PROGMEM
};

#define DEF_NAME(id, text) static const char id[] PROGMEM = text

#if BENCH_AS_PBC
DEF_NAME(nBrakeHold, "BRAKE_HOLD");
DEF_NAME(nMasterKey, "MASTER_KEY");
DEF_NAME(nReverser, "REVERSER");
DEF_NAME(nHandle, "HANDLE");

static const BenchIn kInputs[] PROGMEM = {
    {2, M_MOMENTARY, nBrakeHold},
    {15, M_REV_CYCLE, nReverser},
    {A1, M_TOGGLE, nMasterKey},
};
#elif BENCH_AS_LEFT
DEF_NAME(nDsRelease, "DS_DOOR_RELEASE");
DEF_NAME(nDsAll, "DS_ALL_RELEASE");
DEF_NAME(nDsSdo, "DS_SDO_RELEASE");
DEF_NAME(nDsClose, "DS_DOOR_CLOSE");
DEF_NAME(nCabLight, "CAB_LIGHT");
DEF_NAME(nWhistle, "WHISTLE");
DEF_NAME(nCouple, "COUPLE");

// Wire in this order; leave the later ones off if the kit runs out of buttons.
// (BRAKE_HOLD on D2, REVERSER on D15, MASTER_KEY on A1 and the HANDLE pot moved
// to the PBC module in 0.3.2-bench, so D2, D15 and A1 are free in LEFT mode now.)
static const BenchIn kInputs[] PROGMEM = {
    {3, M_MOMENTARY, nDsRelease},   {4, M_MOMENTARY, nDsAll},
    {9, M_MOMENTARY, nDsSdo},       {10, M_MOMENTARY, nDsClose},
    {16, M_MOMENTARY, nCabLight},   {14, M_MOMENTARY, nWhistle},
    {A2, M_MOMENTARY, nCouple},
};
#else
DEF_NAME(nSand, "SAND");
DEF_NAME(nAwsReset, "AWS_RESET");
DEF_NAME(nTso, "TSO");
DEF_NAME(nDra, "DRA");
// Held for at least ~2 s on the real desk; the PC times the hold, the firmware
// just reports 1 while pressed and 0 on release.
DEF_NAME(nAntiIceBtn, "ANTI_ICE_BTN");

static const BenchIn kInputs[] PROGMEM = {
    {2, M_MOMENTARY, nSand},      {4, M_MOMENTARY, nAwsReset},
    {9, M_MOMENTARY, nTso},       {10, M_TOGGLE, nDra},
    {14, M_MOMENTARY, nAntiIceBtn},  // D3 = LAMP_ANTI_ICE LED; D15, D16 spare
};
#endif

static const uint8_t kInputCount = sizeof(kInputs) / sizeof(kInputs[0]);

static CabDebounce deb[kInputCount];
static uint8_t state[kInputCount];     // toggle / reverser state
static uint8_t reported[kInputCount];  // last value sent

static BenchIn inputAt(uint8_t i) {
  BenchIn e;
  memcpy_P(&e, &kInputs[i], sizeof(e));
  return e;
}

static uint8_t pressed(uint8_t pin) { return digitalRead(pin) ? 0 : 1; }

// Value to report for input i. `edge` is true on the update that saw a press.
static uint8_t valueOf(uint8_t i, uint8_t mode, bool pressEdge) {
  switch (mode) {
    case M_TOGGLE:
      if (pressEdge) state[i] ^= 1;
      return state[i];
    case M_REV_CYCLE:
      if (pressEdge) state[i] = (uint8_t)((state[i] + 1) & 3);
      return state[i];
    default:
      return deb[i].stable;
  }
}

static CabProtocol proto;
static CabShift595 out595;

static void sampleInputs(bool forceReport) {
  for (uint8_t i = 0; i < kInputCount; i++) {
    const BenchIn e = inputAt(i);
    const bool changed = deb[i].update(pressed(e.pin));
    const uint8_t v = valueOf(i, e.mode, changed && deb[i].stable);
    if (forceReport || v != reported[i]) {
      reported[i] = v;
      proto.sendI_P(e.name, v);
    }
  }
}

// ------------------------------------------------------------------- pot ---
static uint16_t potHist[4];
static uint8_t potHistI;
static bool potFilled;
static int potReported = -1;
static uint32_t potLastMs;

static int potAverage() {
  uint32_t sum = 0;
  for (uint8_t i = 0; i < 4; i++) sum += potHist[i];
  return (int)(sum / 4);
}

#if BENCH_AS_PBC
static void sendPot(int v) { proto.sendI_P(nHandle, v); }
static const int kPotMinDelta = CAB_HANDLE_MIN_DELTA;
static const uint32_t kPotMinMs = CAB_HANDLE_MIN_MS;
#else
// CENTRE and LEFT have no analogue input in the protocol, so the pot is a debug print.
static void sendPot(int v) {
  Serial.print(F("LOG POT "));
  Serial.print(v);
  Serial.print('\n');
}
static const int kPotMinDelta = 8;
static const uint32_t kPotMinMs = 100;
#endif

static void samplePot(bool forceReport) {
  potHist[potHistI++ & 3] = analogRead(PIN_POT);
  if (potHistI >= 4) potFilled = true;
  if (!potFilled) return;
  const int avg = potAverage();
  const uint32_t now = millis();
  const int delta = avg > potReported ? avg - potReported : potReported - avg;
  const bool moved = (potReported < 0) || (delta >= kPotMinDelta);
  if (forceReport || (moved && (now - potLastMs) >= kPotMinMs)) {
    potReported = avg;
    potLastMs = now;
    sendPot(avg);
  }
}

// ----------------------------------------------------------------- lamps ---
struct LampEntry {
  const char *name;  // PROGMEM
  uint8_t bit;
};

#if BENCH_AS_LEFT
DEF_NAME(lDsOpen, "LAMP_DS_DOORS_OPEN");
DEF_NAME(lDsClose, "LAMP_DS_DOOR_CLOSE");
DEF_NAME(lMcb, "LAMP_MCB_VCB");
DEF_NAME(lLine, "LAMP_LINE");
DEF_NAME(lSun, "SUNFLOWER");
// Same 595 bits as LEFT.ino.
static const LampEntry kLamps[] PROGMEM = {
    {lDsOpen, 0}, {lDsClose, 3}, {lMcb, 4}, {lLine, 5}, {lSun, 6},
};
#else
DEF_NAME(lDra, "LAMP_DRA");
DEF_NAME(lSand, "LAMP_SAND");
DEF_NAME(lFaultAck, "LAMP_FAULT_ACK");
DEF_NAME(lSpeedo, "LAMP_SPEEDO");
DEF_NAME(lBrake, "LAMP_TPWS_BRAKE");
DEF_NAME(lFault, "LAMP_TPWS_FAULT");
DEF_NAME(lTso, "LAMP_TSO");
DEF_NAME(lSafety, "LAMP_SAFETY_ISO");
DEF_NAME(lBrakeGauge, "LAMP_BRAKE_GAUGE");  // D14 on the real CENTRE; no pin on the bench
DEF_NAME(lAntiIce, "LAMP_ANTI_ICE");        // D15 on the real CENTRE; D3 on the bench
// Same 595 bits as CENTRE.ino.
static const LampEntry kLamps[] PROGMEM = {
    {lDra, 0},   {lSand, 1},  {lFaultAck, 2}, {lSpeedo, 3},
    {lBrake, 4}, {lFault, 5}, {lTso, 6},      {lSafety, 7},
};
DEF_NAME(gSpeedo, "GAUGE_SPEEDO");
DEF_NAME(gMr, "GAUGE_MR");
DEF_NAME(gBc, "GAUGE_BC");
#endif

static bool setLamp(const char *name, int value) {
#if BENCH_AS_PBC
  (void)name;
  (void)value;
  return false;  // PBC has no lamps
#endif
#if !BENCH_AS_LEFT
  // The brake-gauge light is a separate MCU pin on the real CENTRE (D14). On
  // the bench D14 is a button, so accept the command and do nothing.
  if (strcmp_P(name, lBrakeGauge) == 0) return true;
  // Anti-icing lamp: its own MCU pin (D3 on the bench), on/off only.
  if (strcmp_P(name, lAntiIce) == 0) {
    digitalWrite(PIN_LAMP_ANTI_ICE, value != 0 ? HIGH : LOW);
    return true;
  }
#endif
  const uint8_t n = sizeof(kLamps) / sizeof(kLamps[0]);
  for (uint8_t i = 0; i < n; i++) {
    LampEntry e;
    memcpy_P(&e, &kLamps[i], sizeof(e));
    if (strcmp_P(name, e.name) == 0) {
      out595.setBit(e.bit, value != 0);  // on/off only, as on the real modules
      out595.flush();
      return true;
    }
  }
  return false;
}

static bool setGauge(const char *name, int value) {
  (void)value;
#if BENCH_AS_LEFT
  (void)name;
  return false;
#else
  // No stepper on the bench: accept the real CENTRE gauge names and move nothing.
  return strcmp_P(name, gSpeedo) == 0 || strcmp_P(name, gMr) == 0 ||
         strcmp_P(name, gBc) == 0;
#endif
}

static void allOff() {
  out595.allOff();
  out595.flush();
#if !BENCH_AS_LEFT
  digitalWrite(PIN_LAMP_ANTI_ICE, LOW);
#endif
}
static void homeGauges() {}
static void failSafe() { allOff(); }

static void reportAll() {
  sampleInputs(true);
  samplePot(true);
}

static const CabHandlers kHandlers = {setLamp, setGauge, reportAll, allOff,
                                      homeGauges, failSafe};

void setup() {
#if !BENCH_AS_LEFT
  pinMode(PIN_LAMP_ANTI_ICE, OUTPUT);
  digitalWrite(PIN_LAMP_ANTI_ICE, LOW);
#endif
  out595.ser = PIN_595_SER;
  out595.srclk = PIN_595_SRCLK;
  out595.rclk = PIN_595_RCLK;
  out595.oe = PIN_595_OE;
  out595.chips = 1;
  out595.begin();

  for (uint8_t i = 0; i < kInputCount; i++) {
    const BenchIn e = inputAt(i);
    pinMode(e.pin, INPUT_PULLUP);
  }
  delay(5);  // let the pull-ups settle before reading the starting state
  for (uint8_t i = 0; i < kInputCount; i++) {
    const BenchIn e = inputAt(i);
    deb[i].init(pressed(e.pin));
    state[i] = 0;
    reported[i] = valueOf(i, e.mode, false);
  }
  for (uint8_t i = 0; i < 4; i++) potHist[i] = analogRead(PIN_POT);

#if BENCH_BOOT_CHASE && !BENCH_AS_PBC
  for (uint8_t b = 0; b < 8; b++) {
    out595.setAll((uint16_t)1 << b);
    out595.flush();
    delay(80);
  }
#if !BENCH_AS_LEFT
  // Ninth step: the separate anti-icing LED on D3.
  out595.setAll(0);
  out595.flush();
  digitalWrite(PIN_LAMP_ANTI_ICE, HIGH);
  delay(80);
#endif
  allOff();
#endif

  proto.begin(kModuleName, &kHandlers, kFwVersion);
  proto.sendId();
}

void loop() {
  proto.update();
  sampleInputs(false);
  samplePot(false);
}
