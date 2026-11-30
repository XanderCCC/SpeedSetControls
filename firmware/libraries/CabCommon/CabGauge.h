// Non-blocking step/dir driver for an X27.168 on a VID6606 channel.
// Homing sweeps past the zero stop; motion uses a trapezoidal speed profile.
#pragma once

#include <Arduino.h>

// 315 degrees * 12 microsteps/degree. Override in the sketch if calibration
// later shows a different useful travel.
#ifndef CAB_GAUGE_STEPS
#define CAB_GAUGE_STEPS 3780
#endif
#ifndef CAB_GAUGE_HOME_STEPS
#define CAB_GAUGE_HOME_STEPS 4200
#endif
#ifndef CAB_GAUGE_MAX_HZ
#define CAB_GAUGE_MAX_HZ 400
#endif
#ifndef CAB_GAUGE_MIN_HZ
#define CAB_GAUGE_MIN_HZ 80
#endif
#ifndef CAB_GAUGE_ACCEL
#define CAB_GAUGE_ACCEL 2000  // steps/s^2
#endif

class CabGauge {
 public:
  void begin(uint8_t stepPin, uint8_t dirPin, bool invertDir = false);

  // Target in per-mille (0..1000). Ignored while a HOME sweep is running;
  // the target is applied when the sweep finishes.
  void setPermille(int permille);

  // Drive into the zero stop, then sit at 0. Non-blocking.
  void startHome();

  // Move to position 0 without a fresh stop-finding sweep (fail-safe).
  void gotoZero();

  // Call as often as possible from loop(). Never blocks.
  void run();

  bool busy() const { return homing_ || pos_ != target_; }

 private:
  void pulse();
  uint16_t intervalUs() const;

  uint8_t stepPin_;
  uint8_t dirPin_;
  bool invertDir_;
  bool homing_;
  int16_t pos_;
  int16_t target_;
  int16_t pendingTarget_;
  int16_t homeLeft_;
  int16_t speedHz_;  // signed: + toward +pos, - toward -pos, 0 = stopped
  uint32_t lastStepUs_;
};

class CabGaugeBank {
 public:
  static const uint8_t kCount = 3;  // speedo, MR, BC (speed-set bug is fixed, no motor)

  void begin(const uint8_t stepPins[kCount], const uint8_t dirPins[kCount]);
  bool setByName(const char *name, int permille);
  void startHome();
  void gotoZero();
  void run();

 private:
  CabGauge gauges_[kCount];
};
