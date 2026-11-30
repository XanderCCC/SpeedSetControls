#include "CabGauge.h"
#include <string.h>
#include <avr/pgmspace.h>

void CabGauge::begin(uint8_t stepPin, uint8_t dirPin, bool invertDir) {
  stepPin_ = stepPin;
  dirPin_ = dirPin;
  invertDir_ = invertDir;
  homing_ = false;
  pos_ = 0;
  target_ = 0;
  pendingTarget_ = 0;
  homeLeft_ = 0;
  speedHz_ = 0;
  lastStepUs_ = micros();
  pinMode(stepPin_, OUTPUT);
  pinMode(dirPin_, OUTPUT);
  digitalWrite(stepPin_, LOW);
  digitalWrite(dirPin_, invertDir_ ? HIGH : LOW);
}

void CabGauge::setPermille(int permille) {
  if (permille < 0) {
    permille = 0;
  }
  if (permille > 1000) {
    permille = 1000;
  }
  const int16_t steps =
      (int16_t)(((int32_t)permille * CAB_GAUGE_STEPS) / 1000);
  if (homing_) {
    pendingTarget_ = steps;
  } else {
    target_ = steps;
  }
}

void CabGauge::startHome() {
  homing_ = true;
  homeLeft_ = CAB_GAUGE_HOME_STEPS;
  pendingTarget_ = 0;
  target_ = pos_;  // no normal motion until the sweep finishes
  speedHz_ = 0;
}

void CabGauge::gotoZero() {
  if (homing_) {
    pendingTarget_ = 0;
    return;
  }
  target_ = 0;
}

void CabGauge::run() {
  const uint32_t now = micros();

  if (homing_) {
    // Constant conservative rate into the mechanical stop.
    const uint16_t us = (uint16_t)(1000000UL / CAB_GAUGE_MIN_HZ);
    if ((uint32_t)(now - lastStepUs_) < us) {
      return;
    }
    const bool towardZero = true;
    const uint8_t dir = invertDir_ ? (towardZero ? 1 : 0) : (towardZero ? 0 : 1);
    digitalWrite(dirPin_, dir);
    pulse();
    lastStepUs_ = now;
    if (--homeLeft_ <= 0) {
      homing_ = false;
      pos_ = 0;
      target_ = pendingTarget_;
      speedHz_ = 0;
    }
    return;
  }

  const int16_t remaining = (int16_t)(target_ - pos_);
  if (remaining == 0) {
    speedHz_ = 0;
    return;
  }

  const int16_t dir = (remaining > 0) ? 1 : -1;
  const int16_t dist = (remaining > 0) ? remaining : (int16_t)(-remaining);

  // How many steps we need to stop from the current speed: v^2 / (2a).
  const int16_t absSpeed = (speedHz_ >= 0) ? speedHz_ : (int16_t)(-speedHz_);
  const int16_t stopDist =
      (int16_t)(((int32_t)absSpeed * absSpeed) / (2L * CAB_GAUGE_ACCEL) + 1);

  int16_t desired = (int16_t)(dir * (int16_t)CAB_GAUGE_MAX_HZ);
  if (dist <= stopDist) {
    desired = (int16_t)(dir * (int16_t)CAB_GAUGE_MIN_HZ);
  }

  // Integrate acceleration against real time since the last step.
  const uint32_t elapsedUs =
      (now - lastStepUs_ > 50000UL) ? 50000UL : (now - lastStepUs_);
  const int16_t dv =
      (int16_t)(((int32_t)CAB_GAUGE_ACCEL * (int32_t)elapsedUs) / 1000000L);
  const int16_t maxDv = (dv < 1) ? 1 : dv;

  if (speedHz_ < desired) {
    speedHz_ = (int16_t)(speedHz_ + maxDv);
    if (speedHz_ > desired) {
      speedHz_ = desired;
    }
  } else if (speedHz_ > desired) {
    speedHz_ = (int16_t)(speedHz_ - maxDv);
    if (speedHz_ < desired) {
      speedHz_ = desired;
    }
  }

  // Must always move if we have a remaining distance; clamp to min Hz.
  if (speedHz_ == 0 ||
      (dir > 0 && speedHz_ < (int16_t)CAB_GAUGE_MIN_HZ) ||
      (dir < 0 && speedHz_ > (int16_t)(-CAB_GAUGE_MIN_HZ))) {
    speedHz_ = (int16_t)(dir * (int16_t)CAB_GAUGE_MIN_HZ);
  }

  const uint16_t us = intervalUs();
  if ((uint32_t)(now - lastStepUs_) < us) {
    return;
  }

  const bool towardPlus = (speedHz_ > 0);
  const uint8_t pinDir =
      invertDir_ ? (towardPlus ? 0 : 1) : (towardPlus ? 1 : 0);
  digitalWrite(dirPin_, pinDir);
  pulse();
  lastStepUs_ = now;
  pos_ = (int16_t)(pos_ + (towardPlus ? 1 : -1));
}

void CabGauge::pulse() {
  digitalWrite(stepPin_, HIGH);
  delayMicroseconds(4);
  digitalWrite(stepPin_, LOW);
}

uint16_t CabGauge::intervalUs() const {
  int16_t hz = speedHz_;
  if (hz < 0) {
    hz = (int16_t)(-hz);
  }
  if (hz < (int16_t)CAB_GAUGE_MIN_HZ) {
    hz = (int16_t)CAB_GAUGE_MIN_HZ;
  }
  return (uint16_t)(1000000UL / (uint16_t)hz);
}

static const char kNameSpeedo[] PROGMEM = "GAUGE_SPEEDO";
static const char kNameMr[] PROGMEM = "GAUGE_MR";
static const char kNameBc[] PROGMEM = "GAUGE_BC";

static const char *const kGaugeNames[CabGaugeBank::kCount] PROGMEM = {
    kNameSpeedo, kNameMr, kNameBc};

void CabGaugeBank::begin(const uint8_t stepPins[kCount], const uint8_t dirPins[kCount]) {
  for (uint8_t i = 0; i < kCount; i++) {
    gauges_[i].begin(stepPins[i], dirPins[i], false);
  }
  startHome();
}

bool CabGaugeBank::setByName(const char *name, int permille) {
  for (uint8_t i = 0; i < kCount; i++) {
    const char *p = (const char *)pgm_read_word(&kGaugeNames[i]);
    if (strcmp_P(name, p) == 0) {
      gauges_[i].setPermille(permille);
      return true;
    }
  }
  return false;
}

void CabGaugeBank::startHome() {
  for (uint8_t i = 0; i < kCount; i++) {
    gauges_[i].startHome();
  }
}

void CabGaugeBank::gotoZero() {
  for (uint8_t i = 0; i < kCount; i++) {
    gauges_[i].gotoZero();
  }
}

void CabGaugeBank::run() {
  for (uint8_t i = 0; i < kCount; i++) {
    gauges_[i].run();
  }
}
