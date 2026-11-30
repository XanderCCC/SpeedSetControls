// 10 ms stable-state debounce for active-low (and optional inverted) inputs.
#pragma once

#include <Arduino.h>
#include "CabProtocol.h"

struct CabDebounce {
  uint8_t stable;     // last accepted 0/1
  uint8_t candidate;  // raw value being timed
  uint16_t changedAt; // millis() truncated to 16 bits

  void init(uint8_t initial) {
    stable = candidate = initial ? 1 : 0;
    changedAt = (uint16_t)millis();
  }

  // raw is already 0/1 in the "reported" sense (1 = active / pressed / on).
  // Returns true when the stable value changes.
  bool update(uint8_t raw) {
    raw = raw ? 1 : 0;
    const uint16_t now = (uint16_t)millis();
    if (raw != candidate) {
      candidate = raw;
      changedAt = now;
      return false;
    }
    if (raw != stable && (uint16_t)(now - changedAt) >= CAB_DEBOUNCE_MS) {
      stable = raw;
      return true;
    }
    return false;
  }
};

// Decode a one-hot group. bits[i] is the reported 0/1 for position i.
// Returns the position index, or -1 if none or more than one bit is set
// (mid-travel — caller should keep the last valid position and not emit I).
inline int cabDecodeOneHot(const uint8_t *bits, uint8_t count) {
  int found = -1;
  for (uint8_t i = 0; i < count; i++) {
    if (bits[i]) {
      if (found >= 0) {
        return -1;
      }
      found = (int)i;
    }
  }
  return found;
}
