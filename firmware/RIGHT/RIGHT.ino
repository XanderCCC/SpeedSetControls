// Class 375 cab — RIGHT module (right-side door cluster, uncouple, horn,
// wipers, pillar emergency stop). Arduino Pro Micro / Leonardo (ATmega32U4),
// PROTOCOL.md v1. Direct pins, no shift registers.
//
// The SM_* door cluster is the right-side door buttons (names unchanged).
// Buttons are reported raw; the PC applies the hold-Door-Release-then-press
// rule. Red lamps in the three release buttons are wired through the button
// contact (backlight while pressed) and have no firmware outputs.

#include <CabProtocol.h>
#include <CabDebounce.h>
#include <avr/pgmspace.h>

// Inputs (active low except EMG, which is NC-to-GND: HIGH = emergency).
static const uint8_t PIN_DOOR_RELEASE = 2;   // physical: Door Release (SM)
static const uint8_t PIN_ALL_RELEASE  = 3;   // physical: All Release (SM)
static const uint8_t PIN_SDO_RELEASE  = A0;  // SDO Release (SM), spare pin A0/D18
static const uint8_t PIN_DOOR_CLOSE   = 4;   // physical: Door Close / Interlock (SM)
static const uint8_t PIN_UNCOUPLE     = 5;
static const uint8_t PIN_HORN_HIGH    = 6;   // UP
static const uint8_t PIN_HORN_LOW     = 7;   // DOWN
static const uint8_t PIN_WIPER_FAST   = 8;
static const uint8_t PIN_WIPER_SLOW   = 9;
static const uint8_t PIN_WIPER_INT    = 10;
static const uint8_t PIN_HAZARD       = A1;  // Hazard lights, raw button
static const uint8_t PIN_WASH         = A2;  // Wash, momentary
static const uint8_t PIN_EMG          = 14;

// Lamp outputs. D16 and D0 are unused: the red release-button lamps are
// wired through the button contacts, so they are held LOW.
static const uint8_t PIN_LAMP_DOORS_OPEN = 15;
static const uint8_t PIN_LAMP_DR         = 16;  // unused
static const uint8_t PIN_LAMP_AR         = 0;   // unused
static const uint8_t PIN_LAMP_CLOSE      = 1;

static CabProtocol proto;

static const char kNSmRelease[] PROGMEM = "SM_DOOR_RELEASE";
static const char kNSmAll[] PROGMEM     = "SM_ALL_RELEASE";
static const char kNSmSdo[] PROGMEM     = "SM_SDO_RELEASE";
static const char kNSmClose[] PROGMEM   = "SM_DOOR_CLOSE";
static const char kNUncouple[] PROGMEM  = "UNCOUPLE";
static const char kNHazard[] PROGMEM    = "HAZARD_BTN";
static const char kNWash[] PROGMEM      = "WASH_BTN";
static const char kNHorn[] PROGMEM      = "HORN";
static const char kNWiper[] PROGMEM     = "WIPER";
static const char kNEmg[] PROGMEM       = "EMERGENCY_STOP";

enum {
  IN_SM_RELEASE = 0,
  IN_SM_ALL,
  IN_SM_SDO,
  IN_SM_CLOSE,
  IN_UNCOUPLE,
  IN_HAZARD,
  IN_WASH,
  IN_COUNT_SIMPLE
};

static const uint8_t kSimplePins[IN_COUNT_SIMPLE] = {
    PIN_DOOR_RELEASE, PIN_ALL_RELEASE, PIN_SDO_RELEASE, PIN_DOOR_CLOSE,
    PIN_UNCOUPLE, PIN_HAZARD, PIN_WASH};
static const char *const kSimpleNames[IN_COUNT_SIMPLE] PROGMEM = {
    kNSmRelease, kNSmAll, kNSmSdo, kNSmClose, kNUncouple, kNHazard, kNWash};

static CabDebounce debSimple[IN_COUNT_SIMPLE];
static CabDebounce debHornHigh;
static CabDebounce debHornLow;
static CabDebounce debWiperInt;
static CabDebounce debWiperSlow;
static CabDebounce debWiperFast;
static CabDebounce debEmg;
static int8_t horn_ = 0;   // 0=CENTRE, 1=UP, 2=DOWN
static int8_t wiper_ = 0;  // 0=OFF, 1=INT, 2=SLOW, 3=FAST

struct LampEntry {
  const char *name;
  uint8_t pin;
};
static const char kLSmOpen[] PROGMEM  = "LAMP_SM_DOORS_OPEN";
static const char kLSmClose[] PROGMEM = "LAMP_SM_DOOR_CLOSE";

static const LampEntry kLamps[] PROGMEM = {
    {kLSmOpen, PIN_LAMP_DOORS_OPEN},
    {kLSmClose, PIN_LAMP_CLOSE},
};

static const char *nameAt(const char *const *table, uint8_t i) {
  return (const char *)pgm_read_word(&table[i]);
}

static uint8_t readActiveLow(uint8_t pin) {
  return digitalRead(pin) == LOW ? 1 : 0;
}

// EMG: NC contact to GND, pull-up. Closed (not pressed) reads LOW = safe 0.
// Open (pressed or broken wire) reads HIGH = emergency 1.
static uint8_t readEmg() { return digitalRead(PIN_EMG) == HIGH ? 1 : 0; }

static bool setLamp(const char *name, int value) {
  const uint8_t n = sizeof(kLamps) / sizeof(kLamps[0]);
  for (uint8_t i = 0; i < n; i++) {
    LampEntry e;
    memcpy_P(&e, &kLamps[i], sizeof(e));
    if (strcmp_P(name, e.name) == 0) {
      digitalWrite(e.pin, value != 0 ? HIGH : LOW);
      return true;
    }
  }
  return false;
}

static bool setGauge(const char * /*name*/, int /*value*/) { return false; }

static void reportAll();

static void allOff() {
  digitalWrite(PIN_LAMP_DOORS_OPEN, LOW);
  digitalWrite(PIN_LAMP_DR, LOW);
  digitalWrite(PIN_LAMP_AR, LOW);
  digitalWrite(PIN_LAMP_CLOSE, LOW);
}

static void homeGauges() {}
static void failSafe() { allOff(); }

static const CabHandlers kHandlers = {setLamp, setGauge, reportAll, allOff,
                                      homeGauges, failSafe};

static void sampleInputs(bool forceReport) {
  for (uint8_t i = 0; i < IN_COUNT_SIMPLE; i++) {
    const bool changed = debSimple[i].update(readActiveLow(kSimplePins[i]));
    if (forceReport || changed) {
      proto.sendI_P(nameAt(kSimpleNames, i), debSimple[i].stable);
    }
  }

  debHornHigh.update(readActiveLow(PIN_HORN_HIGH));
  debHornLow.update(readActiveLow(PIN_HORN_LOW));
  uint8_t hornBits[3] = {0, debHornHigh.stable, debHornLow.stable};
  // Position 0 (CENTRE) is "neither switch", not a third bit.
  int hornPos;
  if (debHornHigh.stable && debHornLow.stable) {
    hornPos = -1;
  } else if (debHornHigh.stable) {
    hornPos = 1;
  } else if (debHornLow.stable) {
    hornPos = 2;
  } else {
    hornPos = 0;
  }
  if (hornPos >= 0 && (forceReport || hornPos != horn_)) {
    horn_ = (int8_t)hornPos;
    proto.sendI_P(kNHorn, horn_);
  } else if (forceReport) {
    proto.sendI_P(kNHorn, horn_);
  }
  (void)hornBits;

  debWiperInt.update(readActiveLow(PIN_WIPER_INT));
  debWiperSlow.update(readActiveLow(PIN_WIPER_SLOW));
  debWiperFast.update(readActiveLow(PIN_WIPER_FAST));
  uint8_t wiperBits[4] = {0, debWiperInt.stable, debWiperSlow.stable,
                          debWiperFast.stable};
  // OFF is all open, so build a 4-way one-hot including the OFF "bit".
  wiperBits[0] =
      (wiperBits[1] || wiperBits[2] || wiperBits[3]) ? 0 : 1;
  const int wpos = cabDecodeOneHot(wiperBits, 4);
  if (wpos >= 0 && (forceReport || wpos != wiper_)) {
    wiper_ = (int8_t)wpos;
    proto.sendI_P(kNWiper, wiper_);
  } else if (forceReport) {
    proto.sendI_P(kNWiper, wiper_);
  }

  const bool emgChanged = debEmg.update(readEmg());
  if (forceReport || emgChanged) {
    proto.sendI_P(kNEmg, debEmg.stable);
  }
}

static void reportAll() { sampleInputs(true); }

void setup() {
  const uint8_t inputs[] = {
      PIN_DOOR_RELEASE, PIN_ALL_RELEASE, PIN_SDO_RELEASE, PIN_DOOR_CLOSE,
      PIN_UNCOUPLE,     PIN_HAZARD,      PIN_WASH,        PIN_HORN_HIGH,
      PIN_HORN_LOW,     PIN_WIPER_FAST,  PIN_WIPER_SLOW,  PIN_WIPER_INT,
      PIN_EMG};
  for (uint8_t i = 0; i < sizeof(inputs); i++) {
    pinMode(inputs[i], INPUT_PULLUP);
  }

  const uint8_t lamps[] = {PIN_LAMP_DOORS_OPEN, PIN_LAMP_DR, PIN_LAMP_AR,
                           PIN_LAMP_CLOSE};
  for (uint8_t i = 0; i < sizeof(lamps); i++) {
    pinMode(lamps[i], OUTPUT);
    digitalWrite(lamps[i], LOW);
  }

  for (uint8_t i = 0; i < IN_COUNT_SIMPLE; i++) {
    debSimple[i].init(readActiveLow(kSimplePins[i]));
  }
  debHornHigh.init(readActiveLow(PIN_HORN_HIGH));
  debHornLow.init(readActiveLow(PIN_HORN_LOW));
  if (debHornHigh.stable && !debHornLow.stable) {
    horn_ = 1;
  } else if (debHornLow.stable && !debHornHigh.stable) {
    horn_ = 2;
  } else {
    horn_ = 0;
  }

  debWiperInt.init(readActiveLow(PIN_WIPER_INT));
  debWiperSlow.init(readActiveLow(PIN_WIPER_SLOW));
  debWiperFast.init(readActiveLow(PIN_WIPER_FAST));
  if (debWiperInt.stable) {
    wiper_ = 1;
  } else if (debWiperSlow.stable) {
    wiper_ = 2;
  } else if (debWiperFast.stable) {
    wiper_ = 3;
  } else {
    wiper_ = 0;
  }

  debEmg.init(readEmg());

  proto.begin("RIGHT", &kHandlers);
  proto.sendId();
}

void loop() {
  proto.update();
  sampleInputs(false);
}
