// Class 375 cab — CENTRE module (gauges, TPWS, DRA, sand, speed-set, AWS).
// Arduino Pro Micro / Leonardo (ATmega32U4), PROTOCOL.md v1.
//
// Direct VID6606 step/dir hookup (default). A PoStepVID6606 three-wire
// adapter is not compiled in; see the TODO in README.md.

#include <CabProtocol.h>
#include <CabShift.h>
#include <CabDebounce.h>
#include <CabGauge.h>
#include <avr/pgmspace.h>

static const uint8_t PIN_165_PL    = 2;
static const uint8_t PIN_165_CP    = 3;
static const uint8_t PIN_165_Q7    = 4;
static const uint8_t PIN_595_SER   = 5;
static const uint8_t PIN_595_SRCLK = 6;
static const uint8_t PIN_595_RCLK  = 7;
static const uint8_t PIN_595_OE    = 8;

static const uint8_t PIN_STEP_SPEEDO    = 9;
static const uint8_t PIN_DIR_SPEEDO     = 10;
// D14 is the brake-gauge light (no hardware PWM on this pin: on/off only).
// D15 and A0 remain spare (speed-set bug is fixed in place, no motor).
static const uint8_t PIN_LAMP_BRAKE_GAUGE = 14;
static const uint8_t PIN_STEP_MR        = 16;
static const uint8_t PIN_DIR_MR         = A1;
static const uint8_t PIN_STEP_BC        = A2;
static const uint8_t PIN_DIR_BC         = A3;

// 74HC165 bits (active low).
static const uint8_t BIT_DRA          = 0;
static const uint8_t BIT_SAND         = 1;
static const uint8_t BIT_FAULT_ACK    = 2;
static const uint8_t BIT_SPEEDSET_DN  = 3;  // 3-pos sprung: down
static const uint8_t BIT_SPEEDSET_UP  = 4;  // 3-pos sprung: up
static const uint8_t BIT_SPEEDSET_BTN = 5;
static const uint8_t BIT_AWS_RESET    = 6;
static const uint8_t BIT_TSO          = 7;  // physical: Train Stop Override

// 74HC595 bits. All eight are now used. LAMP_TPWS_BRAKE / LAMP_TPWS_FAULT
// stay on bits 4 and 5. LAMP_BRAKE_GAUGE is a separate MCU pin (D14).
static const uint8_t OUT_DRA        = 0;
static const uint8_t OUT_SAND       = 1;
static const uint8_t OUT_FAULT_ACK  = 2;
static const uint8_t OUT_SPEEDO     = 3;
static const uint8_t OUT_TPWS_BRAKE = 4;
static const uint8_t OUT_TPWS_FAULT = 5;
static const uint8_t OUT_TSO        = 6;
static const uint8_t OUT_SAFETY_ISO = 7;

static CabProtocol proto;
static CabShift165 in165 = {PIN_165_PL, PIN_165_CP, PIN_165_Q7, 1};
static CabShift595 out595;
static CabGaugeBank gauges;

enum {
  IN_DRA = 0,
  IN_SAND,
  IN_FAULT_ACK,
  IN_SPEEDSET_BTN,
  IN_AWS_RESET,
  IN_TSO,
  IN_COUNT_BITS
};

static const char kNTso[] PROGMEM          = "TSO";
static const char kNSpeedsetSw[] PROGMEM   = "SPEEDSET_SW";
static const char kNSpeedsetBtn[] PROGMEM  = "SPEEDSET_BTN";
static const char kNDra[] PROGMEM          = "DRA";
static const char kNSand[] PROGMEM         = "SAND";
static const char kNFaultAck[] PROGMEM     = "FAULT_ACK";
static const char kNAwsReset[] PROGMEM     = "AWS_RESET";

static const char *const kBitNames[IN_COUNT_BITS] PROGMEM = {
    kNDra, kNSand, kNFaultAck, kNSpeedsetBtn, kNAwsReset, kNTso};

static const uint8_t kBitMap[IN_COUNT_BITS] = {
    BIT_DRA, BIT_SAND, BIT_FAULT_ACK, BIT_SPEEDSET_BTN, BIT_AWS_RESET, BIT_TSO};

static CabDebounce debBits[IN_COUNT_BITS];
static CabDebounce debSpeedDn;
static CabDebounce debSpeedUp;
static uint8_t speedsetSw_ = 1;  // 0=DOWN 1=OFF 2=UP

struct LampEntry {
  const char *name;
  uint8_t bit;
};
static const char kLBrake[] PROGMEM     = "LAMP_TPWS_BRAKE";
static const char kLFault[] PROGMEM     = "LAMP_TPWS_FAULT";
static const char kLSafetyIso[] PROGMEM = "LAMP_SAFETY_ISO";
static const char kLSand[] PROGMEM      = "LAMP_SAND";
static const char kLFaultAckL[] PROGMEM = "LAMP_FAULT_ACK";
static const char kLDra[] PROGMEM       = "LAMP_DRA";
static const char kLTso[] PROGMEM       = "LAMP_TSO";
static const char kLSpeedo[] PROGMEM    = "LAMP_SPEEDO";
static const char kLBrakeGauge[] PROGMEM = "LAMP_BRAKE_GAUGE";

static const LampEntry kLamps[] PROGMEM = {
    {kLDra, OUT_DRA},              {kLSand, OUT_SAND},
    {kLFaultAckL, OUT_FAULT_ACK},  {kLSpeedo, OUT_SPEEDO},
    {kLTso, OUT_TSO},              {kLSafetyIso, OUT_SAFETY_ISO},
    {kLBrake, OUT_TPWS_BRAKE},     {kLFault, OUT_TPWS_FAULT},
};

static const char *nameAt(const char *const *table, uint8_t i) {
  return (const char *)pgm_read_word(&table[i]);
}

static bool setLamp(const char *name, int value) {
  // D14 has no hardware PWM on the 32u4; treat any non-zero as on.
  if (strcmp_P(name, kLBrakeGauge) == 0) {
    digitalWrite(PIN_LAMP_BRAKE_GAUGE, value != 0 ? HIGH : LOW);
    return true;
  }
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

static bool setGauge(const char *name, int value) {
  return gauges.setByName(name, value);
}

static void reportAll();

static void allOff() {
  out595.allOff();
  out595.flush();
  digitalWrite(PIN_LAMP_BRAKE_GAUGE, LOW);
}

static void homeGauges() { gauges.startHome(); }

static void failSafe() {
  allOff();
  gauges.gotoZero();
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

  // SPEEDSET_SW is a Selector: 0=DOWN, 1=OFF (centred), 2=UP.
  // Hardware is a 3-position sprung rotary on two 165 bits.
  debSpeedDn.update(cabActiveLow(raw, BIT_SPEEDSET_DN));
  debSpeedUp.update(cabActiveLow(raw, BIT_SPEEDSET_UP));
  const uint8_t sw = debSpeedDn.stable ? 0 : (debSpeedUp.stable ? 2 : 1);
  if (forceReport || sw != speedsetSw_) {
    speedsetSw_ = sw;
    proto.sendI_P(kNSpeedsetSw, speedsetSw_);
  }

  // TPWS_ACK and TPWS_OVERRIDE have been removed from the protocol.
  // L / G with those names returns ERR UNKNOWN_CONTROL.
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

  pinMode(PIN_LAMP_BRAKE_GAUGE, OUTPUT);
  digitalWrite(PIN_LAMP_BRAKE_GAUGE, LOW);

  const uint8_t stepPins[CabGaugeBank::kCount] = {PIN_STEP_SPEEDO, PIN_STEP_MR,
                                                  PIN_STEP_BC};
  const uint8_t dirPins[CabGaugeBank::kCount] = {PIN_DIR_SPEEDO, PIN_DIR_MR,
                                                 PIN_DIR_BC};
  gauges.begin(stepPins, dirPins);

  const uint16_t raw = in165.read();
  for (uint8_t i = 0; i < IN_COUNT_BITS; i++) {
    debBits[i].init(cabActiveLow(raw, kBitMap[i]));
  }
  debSpeedDn.init(cabActiveLow(raw, BIT_SPEEDSET_DN));
  debSpeedUp.init(cabActiveLow(raw, BIT_SPEEDSET_UP));
  speedsetSw_ = debSpeedDn.stable ? 0 : (debSpeedUp.stable ? 2 : 1);

  proto.begin("CENTRE", &kHandlers);
  proto.sendId();
}

void loop() {
  gauges.run();
  proto.update();
  sampleInputs(false);
}
