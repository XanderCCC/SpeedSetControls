// Shared PROTOCOL.md v1 parser and line I/O for the 375 cab Pro Micros.
// Keep this header light: the 32u4 only has 2.5 KB of SRAM.
#pragma once

#include <Arduino.h>

#ifndef CAB_FW_VERSION
#define CAB_FW_VERSION        "0.1.0"
#endif
#define CAB_PROTOCOL_VERSION  1
#define CAB_LINE_MAX          96
#define CAB_DEBOUNCE_MS       10
#define CAB_FAILSAFE_MS       3000UL
#define CAB_HANDLE_MIN_DELTA  3
#define CAB_HANDLE_MIN_MS     20   // 50 lines/s max
#define CAB_NAME_MAX          24

// Callbacks implemented by each sketch. Unknown / out-of-range L and G
// commands must return false so the parser can emit the right ERR line.
struct CabHandlers {
  // Return true if the name is an LED/lamp on this module and the value
  // was applied. Value is already checked to be 0..255.
  bool (*setLamp)(const char *name, int value);
  // Return true if the name is a gauge on this module and the value
  // was applied. Value is already checked to be 0..1000.
  bool (*setGauge)(const char *name, int value);
  void (*sync)();
  void (*allOff)();
  void (*home)();
  void (*failSafe)();
};

class CabProtocol {
 public:
  // fwVersion (optional, must outlive the object) overrides CAB_FW_VERSION in the ID line.
  void begin(const char *moduleName, const CabHandlers *handlers,
             const char *fwVersion = nullptr);

  // Call from loop(). Reads serial, dispatches commands, watches the
  // 3 s PC-silence fail-safe, and re-announces ID when the USB port opens.
  void update();

  void sendId();
  void sendI(const char *name, int value);
  void sendI_P(const char *nameProgmem, int value);
  void sendPong();
  void sendErr(const __FlashStringHelper *code);
  void sendErr(const __FlashStringHelper *code, const char *detail);
  void sendErr_P(const __FlashStringHelper *code, const char *detailProgmem);
  void sendLog(const __FlashStringHelper *text);

  // True once a WHO has been seen after boot or after a fail-safe trip.
  bool linked() const { return linked_; }

  // Millis of the last complete line from the PC (0 if none yet).
  uint32_t lastPcMs() const { return lastPcMs_; }

 private:
  void pollSerial();
  void handleLine();
  void onFailSafe();
  static bool parseIntToken(const char *s, int *out);
  static bool validName(const char *s);

  const char *module_;
  const char *fwVersion_;
  const CabHandlers *handlers_;
  char line_[CAB_LINE_MAX + 1];
  uint8_t length_;
  bool overflow_;
  bool linked_;
  bool failSafe_;
  bool serialWasOpen_;
  uint32_t lastPcMs_;
};
