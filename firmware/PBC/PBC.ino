// Class 375 cab: PBC module (driving controls unit). Standalone, can be used
// without the desk. Arduino Pro Micro / Leonardo (ATmega32U4), PROTOCOL.md v1.
// ID line: "ID PBC <firmware> 1".  Inputs only: no lamps, no gauges.
//
// 0.3.0 (9 Dec 2026): new. MASTER_KEY, REVERSER, HANDLE and BRAKE_HOLD moved
// here from LEFT (same names and ranges, panels.json module "PBC").
//
// Musk step 2 (delete): only four controls, so NO shift register. Every switch
// goes straight to a Pro Micro pin with INPUT_PULLUP (no resistors). Each
// switch has one leg on its pin and the other leg on GND.
//
// FIRST-GUESS PIN MAP. Squishy checks and changes it once the real parts are
// chosen; it is only these constants.
//
//   Pro Micro pin | Control      | Wiring                                | Sends
//   --------------+--------------+---------------------------------------+---------------------
//   D2            | MASTER_KEY   | key switch: pin <-> GND (closed = on) | I MASTER_KEY 0/1
//   D3            | BRAKE_HOLD   | push button: pin <-> GND (pressed)    | I BRAKE_HOLD 0/1
//   D4            | REVERSER F   | rotary position F  -> pin, common GND | I REVERSER 1
//   D5            | REVERSER N   | rotary position N  -> pin, common GND | I REVERSER 2
//   D6            | REVERSER R   | rotary position R  -> pin, common GND | I REVERSER 3
//   (no pin)      | REVERSER OFF | OFF position goes to NOTHING          | I REVERSER 0
//   A0            | HANDLE       | pot: outer legs VCC and GND, wiper A0 | I HANDLE 0..1023
//   VCC, GND      | power        | USB 5 V from the PC                   |
//
// Reverser: the common of the 4-position rotary goes to GND; F, N and R each go
// to their own pin; the OFF position is left unwired. OFF is reported when none
// of D4/D5/D6 is grounded for 150 ms (the wait ignores the gap while the switch
// turns between two positions). If two are grounded at once the last position is
// kept. A broken wire therefore reads OFF, which is the safe direction.
//
// Handle: raw 0..1023, same 4-sample average and rate limit as LEFT had. If the
// handle reads backwards (brake high, power low) swap the pot's outer legs.

#include <CabProtocol.h>
#include <CabDebounce.h>
#include <avr/pgmspace.h>

static const char kFwVersion[] = "0.3.0";  // shown in the ID line

static const uint8_t PIN_MASTER_KEY = 2;
static const uint8_t PIN_BRAKE_HOLD = 3;
static const uint8_t PIN_REV_F      = 4;
static const uint8_t PIN_REV_N      = 5;
static const uint8_t PIN_REV_R      = 6;
static const uint8_t PIN_HANDLE     = A0;

static const uint16_t REV_OFF_MS = 150;  // none grounded for this long = OFF

static CabProtocol proto;

static const char kNMasterKey[] PROGMEM = "MASTER_KEY";
static const char kNReverser[] PROGMEM  = "REVERSER";
static const char kNHandle[] PROGMEM    = "HANDLE";
static const char kNBrakeHold[] PROGMEM = "BRAKE_HOLD";

static CabDebounce debKey;
static CabDebounce debHold;
static CabDebounce debRev[3];  // F, N, R
static int8_t reverser_ = 0;   // 0=OFF, 1=F, 2=N, 3=R
static uint16_t revNoneSince_;
static bool revNone_;

static int handleReported_ = -1;
static uint16_t handleHist_[4];
static uint8_t handleHistI_;
static uint32_t handleLastMs_;
static bool handleFilled_;

static inline uint8_t pressed(uint8_t pin) { return digitalRead(pin) ? 0 : 1; }

// PBC has no lamps and no gauges: every L / G returns ERR UNKNOWN_CONTROL.
static bool setLamp(const char * /*name*/, int /*value*/) { return false; }
static bool setGauge(const char * /*name*/, int /*value*/) { return false; }

static void reportAll();

static void nothing() {}

// Inputs only: nothing to switch off on ALLOFF or when the PC goes quiet.
static const CabHandlers kHandlers = {setLamp, setGauge, reportAll, nothing,
                                      nothing, nothing};

static void sampleInputs(bool forceReport) {
  if (debKey.update(pressed(PIN_MASTER_KEY)) || forceReport) {
    proto.sendI_P(kNMasterKey, debKey.stable);
  }
  if (debHold.update(pressed(PIN_BRAKE_HOLD)) || forceReport) {
    proto.sendI_P(kNBrakeHold, debHold.stable);
  }

  static const uint8_t revPins[3] = {PIN_REV_F, PIN_REV_N, PIN_REV_R};
  uint8_t active = 0;
  int8_t which = 0;
  for (uint8_t i = 0; i < 3; i++) {
    debRev[i].update(pressed(revPins[i]));
    if (debRev[i].stable) {
      active++;
      which = (int8_t)(i + 1);
    }
  }
  const uint16_t now = (uint16_t)millis();
  int8_t pos = reverser_;  // two at once (mid-turn): keep the last position
  if (active == 1) {
    pos = which;
    revNone_ = false;
  } else if (active == 0) {
    if (!revNone_) {
      revNone_ = true;
      revNoneSince_ = now;
    }
    if ((uint16_t)(now - revNoneSince_) >= REV_OFF_MS) {
      pos = 0;
    }
  }
  if (pos != reverser_ || forceReport) {
    reverser_ = pos;
    proto.sendI_P(kNReverser, reverser_);
  }

  handleHist_[handleHistI_++ & 3] = analogRead(PIN_HANDLE);
  if (handleHistI_ >= 4) {
    handleFilled_ = true;
  }
  if (handleFilled_) {
    uint32_t sum = 0;
    for (uint8_t i = 0; i < 4; i++) {
      sum += handleHist_[i];
    }
    const int avg = (int)(sum / 4);
    const uint32_t t = millis();
    const bool moved = (handleReported_ < 0) ||
                       (avg - handleReported_ >= CAB_HANDLE_MIN_DELTA) ||
                       (handleReported_ - avg >= CAB_HANDLE_MIN_DELTA);
    if (forceReport || (moved && (t - handleLastMs_) >= CAB_HANDLE_MIN_MS)) {
      handleReported_ = avg;
      handleLastMs_ = t;
      proto.sendI_P(kNHandle, handleReported_);
    }
  } else if (forceReport) {
    proto.sendI_P(kNHandle, (int)analogRead(PIN_HANDLE));
  }
}

static void reportAll() { sampleInputs(true); }

void setup() {
  pinMode(PIN_MASTER_KEY, INPUT_PULLUP);
  pinMode(PIN_BRAKE_HOLD, INPUT_PULLUP);
  pinMode(PIN_REV_F, INPUT_PULLUP);
  pinMode(PIN_REV_N, INPUT_PULLUP);
  pinMode(PIN_REV_R, INPUT_PULLUP);
  delay(5);  // let the pull-ups settle before reading the starting state

  debKey.init(pressed(PIN_MASTER_KEY));
  debHold.init(pressed(PIN_BRAKE_HOLD));
  const uint8_t revPins[3] = {PIN_REV_F, PIN_REV_N, PIN_REV_R};
  uint8_t active = 0;
  for (uint8_t i = 0; i < 3; i++) {
    debRev[i].init(pressed(revPins[i]));
    if (debRev[i].stable) {
      active++;
      reverser_ = (int8_t)(i + 1);
    }
  }
  if (active != 1) {
    reverser_ = 0;  // none (OFF) or an impossible double: start at OFF
  }
  revNone_ = (active == 0);
  revNoneSince_ = (uint16_t)millis();

  handleHistI_ = 0;
  handleFilled_ = false;
  handleReported_ = -1;
  handleLastMs_ = 0;
  for (uint8_t i = 0; i < 4; i++) {
    handleHist_[i] = analogRead(PIN_HANDLE);
  }

  proto.begin("PBC", &kHandlers, kFwVersion);
  proto.sendId();
}

void loop() {
  proto.update();
  sampleInputs(false);
}
