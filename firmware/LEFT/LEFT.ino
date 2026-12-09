// Class 375 cab — LEFT module (desk left plate + motion module).
// 0.3.0 (9 Dec 2026): MASTER_KEY, REVERSER, HANDLE and BRAKE_HOLD moved to the
// new PBC module (see PBC/PBC.ino). LEFT no longer reads or sends them. The
// wiring is unchanged: 165 #1 bits 6-7, 165 #2 bits 8-11 and A0 are now spare.
// 0.2.0 (5 Dec 2026): agreed controls list (no speed-set work here). The white
// button next to the Line lamp is not an MCB/VCB input: Line/MCB-VCB are lamps
// only. LAMP_MCB_VCB is unchanged. 165 #2 bit 5 stays spare.
// Arduino Pro Micro / Leonardo (ATmega32U4), PROTOCOL.md v1.
//
// Pin assignments from "375 Cab — Pin Map and Parts List".
// Protocol control names come from panels.json and are implemented as-is.
// The DS_* door cluster is the driver's left-side door buttons (names
// unchanged). Extra hardware that the protocol does not name is wired but
// unused; see MISMATCHES.md and the TODOs below.

#include <CabProtocol.h>
#include <CabShift.h>
#include <CabDebounce.h>
#include <avr/pgmspace.h>

static const char kFwVersion[] = "0.3.0";  // shown in the ID line

static const uint8_t PIN_165_PL   = 2;
static const uint8_t PIN_165_CP   = 3;
static const uint8_t PIN_165_Q7   = 4;
static const uint8_t PIN_595_SER  = 5;
static const uint8_t PIN_595_SRCLK = 6;
static const uint8_t PIN_595_RCLK = 7;
static const uint8_t PIN_595_OE   = 8;

// 74HC165 #1 bits (active low, switch to GND).
static const uint8_t BIT_CAB_LIGHT    = 0;
static const uint8_t BIT_WHISTLE      = 1;
static const uint8_t BIT_COUPLE       = 2;
static const uint8_t BIT_DOOR_RELEASE = 3;  // physical: Door Release (DS)
static const uint8_t BIT_ALL_RELEASE  = 4;  // physical: All Release (DS)
static const uint8_t BIT_DOOR_CLOSE   = 5;  // physical: Door Close / Interlock (DS)
// bits 6-7 spare (were MASTER_KEY and BRAKE_HOLD, now on PBC)
// 74HC165 #2 bits.
// bits 8-11 spare (were the reverser, now on PBC)
static const uint8_t BIT_SDO_RELEASE  = 12;  // #2 bit 4: SDO Release (DS)
// bits 13-15 spare

// 74HC595 bit numbers (one chip, bits 0..7). No notch LEDs: the PBC markings are printed.
// Bits 1 and 2 are unused: the red lamps in Door Release / All Release / SDO
// Release are wired through the button contact (backlight while pressed).
// Bit 7 is spare. Blue interlock lamp is a normal PC-driven output (bit 3).
static const uint8_t OUT_DOORS_OPEN = 0;
static const uint8_t OUT_DOOR_CLOSE = 3;
static const uint8_t OUT_MCB_VCB    = 4;
static const uint8_t OUT_LINE       = 5;
static const uint8_t OUT_SUNFLOWER  = 6;

static CabProtocol proto;
static CabShift165 in165 = {PIN_165_PL, PIN_165_CP, PIN_165_Q7, 2};
static CabShift595 out595;

enum {
  IN_DS_DOOR_RELEASE = 0,
  IN_DS_ALL_RELEASE,
  IN_DS_SDO_RELEASE,
  IN_DS_DOOR_CLOSE,
  IN_CAB_LIGHT,
  IN_WHISTLE,
  IN_COUPLE,
  IN_COUNT_BITS
};

static const char kNDsRelease[] PROGMEM = "DS_DOOR_RELEASE";
static const char kNDsAll[] PROGMEM     = "DS_ALL_RELEASE";
static const char kNDsSdo[] PROGMEM     = "DS_SDO_RELEASE";
static const char kNDsClose[] PROGMEM   = "DS_DOOR_CLOSE";
static const char kNCabLight[] PROGMEM  = "CAB_LIGHT";
static const char kNWhistle[] PROGMEM   = "WHISTLE";
static const char kNCouple[] PROGMEM    = "COUPLE";

static const char *const kBitNames[IN_COUNT_BITS] PROGMEM = {
    kNDsRelease, kNDsAll, kNDsSdo, kNDsClose,
    kNCabLight, kNWhistle, kNCouple};

static const uint8_t kBitMap[IN_COUNT_BITS] = {
    BIT_DOOR_RELEASE, BIT_ALL_RELEASE,
    BIT_SDO_RELEASE, BIT_DOOR_CLOSE, BIT_CAB_LIGHT, BIT_WHISTLE, BIT_COUPLE};

static CabDebounce debBits[IN_COUNT_BITS];

struct LampEntry {
  const char *name;
  uint8_t bit;
};
static const char kLMcb[] PROGMEM       = "LAMP_MCB_VCB";
static const char kLLine[] PROGMEM      = "LAMP_LINE";
static const char kLSun[] PROGMEM       = "SUNFLOWER";
static const char kLDsOpen[] PROGMEM    = "LAMP_DS_DOORS_OPEN";
static const char kLDsClose[] PROGMEM   = "LAMP_DS_DOOR_CLOSE";

static const LampEntry kLamps[] PROGMEM = {
    {kLMcb, OUT_MCB_VCB},        {kLLine, OUT_LINE},
    {kLSun, OUT_SUNFLOWER},      {kLDsOpen, OUT_DOORS_OPEN},
    {kLDsClose, OUT_DOOR_CLOSE},
};

static const char *nameAt(const char *const *table, uint8_t i) {
  return (const char *)pgm_read_word(&table[i]);
}

static bool setLamp(const char *name, int value) {
  const uint8_t n = sizeof(kLamps) / sizeof(kLamps[0]);
  for (uint8_t i = 0; i < n; i++) {
    LampEntry e;
    memcpy_P(&e, &kLamps[i], sizeof(e));
    if (strcmp_P(name, e.name) == 0) {
      out595.setBit(e.bit, value != 0);
      out595.flush();
      return true;
    }
  }
  return false;
}

static bool setGauge(const char * /*name*/, int /*value*/) {
  return false;
}

static void reportAll();

static void allOff() {
  out595.allOff();
  out595.flush();
}

static void homeGauges() {
  // LEFT has no gauges.
}

static void failSafe() {
  allOff();
}

static const CabHandlers kHandlers = {setLamp, setGauge, reportAll, allOff,
                                      homeGauges, failSafe};

static void sampleInputs(bool forceReport) {
  const uint16_t raw = in165.read();

  for (uint8_t i = 0; i < IN_COUNT_BITS; i++) {
    const uint8_t level = cabActiveLow(raw, kBitMap[i]);
    const bool changed = debBits[i].update(level);
    if (forceReport || changed) {
      proto.sendI_P(nameAt(kBitNames, i), debBits[i].stable);
    }
  }
}

static void reportAll() { sampleInputs(true); }

void setup() {
  in165.begin();
  out595.ser = PIN_595_SER;
  out595.srclk = PIN_595_SRCLK;
  out595.rclk = PIN_595_RCLK;
  out595.oe = PIN_595_OE;
  out595.chips = 1;
  out595.begin();

  const uint16_t raw = in165.read();
  for (uint8_t i = 0; i < IN_COUNT_BITS; i++) {
    debBits[i].init(cabActiveLow(raw, kBitMap[i]));
  }
  proto.begin("LEFT", &kHandlers, kFwVersion);
  proto.sendId();
}

void loop() {
  proto.update();
  sampleInputs(false);
}
