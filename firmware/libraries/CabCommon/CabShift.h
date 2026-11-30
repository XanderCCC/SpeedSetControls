// 74HC165 input and 74HC595 output helpers. Bit 0 of each chip is Q0.
#pragma once

#include <Arduino.h>

struct CabShift165 {
  uint8_t pl;
  uint8_t cp;
  uint8_t data;
  uint8_t chips; // 1 or 2

  void begin() const {
    pinMode(pl, OUTPUT);
    pinMode(cp, OUTPUT);
    pinMode(data, INPUT);
    digitalWrite(pl, HIGH);
    digitalWrite(cp, LOW);
  }

  // Returns up to 16 bits: low byte is chip 1 (the chip whose Q7 is wired
  // to the MCU), bit 0 = that chip's Q0. High byte is chip 2.
  uint16_t read() const {
    digitalWrite(pl, LOW);
    delayMicroseconds(5);
    digitalWrite(pl, HIGH);
    delayMicroseconds(1);

    uint16_t value = 0;
    const uint8_t nbits = (uint8_t)(chips * 8);
    for (uint8_t i = 0; i < nbits; i++) {
      const uint8_t level = digitalRead(data) ? 1 : 0;
      // First bit out is Q7 of the chip closest to the MCU.
      const uint8_t chip = i / 8;
      const uint8_t q = (uint8_t)(7 - (i % 8));
      if (level) {
        value |= (uint16_t)1 << (chip * 8 + q);
      }
      digitalWrite(cp, HIGH);
      delayMicroseconds(1);
      digitalWrite(cp, LOW);
      delayMicroseconds(1);
    }
    return value;
  }
};

struct CabShift595 {
  uint8_t ser;
  uint8_t srclk;
  uint8_t rclk;
  int8_t oe;   // -1 if OE is strapped to GND
  uint8_t chips;
  uint16_t shadow;

  void begin() {
    pinMode(ser, OUTPUT);
    pinMode(srclk, OUTPUT);
    pinMode(rclk, OUTPUT);
    digitalWrite(ser, LOW);
    digitalWrite(srclk, LOW);
    digitalWrite(rclk, LOW);
    if (oe >= 0) {
      pinMode((uint8_t)oe, OUTPUT);
      digitalWrite((uint8_t)oe, LOW); // enable outputs
    }
    shadow = 0;
    flush();
  }

  void setBit(uint8_t bit, bool on) {
    if (on) {
      shadow |= (uint16_t)1 << bit;
    } else {
      shadow &= ~((uint16_t)1 << bit);
    }
  }

  void setAll(uint16_t bits) { shadow = bits; }

  void allOff() { shadow = 0; }

  void flush() const {
    const uint8_t nbits = (uint8_t)(chips * 8);
    // Shift chip N first so chip 1 (closest to MCU, first 8 bits of shadow)
    // ends up in the first register in the daisy chain.
    for (int8_t i = (int8_t)(nbits - 1); i >= 0; i--) {
      digitalWrite(ser, (shadow >> i) & 1);
      digitalWrite(srclk, HIGH);
      delayMicroseconds(1);
      digitalWrite(srclk, LOW);
    }
    digitalWrite(rclk, HIGH);
    delayMicroseconds(1);
    digitalWrite(rclk, LOW);
  }
};

// Invert a raw 165/direct pin that is wired active-low (switch to GND,
// pull-up). 1 = closed / pressed / on.
inline uint8_t cabActiveLow(uint16_t bits, uint8_t bit) {
  return ((bits >> bit) & 1) ? 0 : 1;
}
