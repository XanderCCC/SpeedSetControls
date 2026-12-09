#include "CabProtocol.h"

void CabProtocol::begin(const char *moduleName, const CabHandlers *handlers,
                        const char *fwVersion) {
  module_ = moduleName;
  fwVersion_ = fwVersion;
  handlers_ = handlers;
  length_ = 0;
  overflow_ = false;
  linked_ = false;
  failSafe_ = false;
  serialWasOpen_ = false;
  lastPcMs_ = 0;
  Serial.begin(115200);
}

void CabProtocol::update() {
  const bool open = Serial;
  if (open && !serialWasOpen_) {
    length_ = 0;
    overflow_ = false;
    sendId();
  }
  serialWasOpen_ = open;

  pollSerial();

  if (lastPcMs_ != 0 && !failSafe_ &&
      (millis() - lastPcMs_) >= CAB_FAILSAFE_MS) {
    onFailSafe();
  }
}

void CabProtocol::pollSerial() {
  while (Serial.available() > 0) {
    const char c = (char)Serial.read();
    if (c == '\n' || c == '\r') {
      if (c == '\r' && Serial.peek() == '\n') {
        Serial.read();
      }
      if (overflow_) {
        overflow_ = false;
        length_ = 0;
        sendErr(F("BAD_ARG"));
        lastPcMs_ = millis();
        continue;
      }
      line_[length_] = '\0';
      if (length_ > 0) {
        handleLine();
      }
      lastPcMs_ = millis();
      length_ = 0;
    } else if (length_ >= CAB_LINE_MAX) {
      overflow_ = true;
    } else {
      line_[length_++] = c;
    }
  }
}

void CabProtocol::handleLine() {
  // Trim leading spaces.
  char *p = line_;
  while (*p == ' ') {
    p++;
  }
  if (*p == '\0' || *p == '#') {
    return;
  }

  // Split verb and remainder.
  char *verb = p;
  while (*p && *p != ' ') {
    p++;
  }
  if (*p == ' ') {
    *p++ = '\0';
    while (*p == ' ') {
      p++;
    }
  }

  if (strcmp(verb, "WHO") == 0) {
    if (*p) {
      sendErr(F("BAD_ARG"), "WHO");
      return;
    }
    failSafe_ = false;
    linked_ = true;
    sendId();
    return;
  }
  if (strcmp(verb, "PING") == 0) {
    if (*p) {
      sendErr(F("BAD_ARG"), "PING");
      return;
    }
    sendPong();
    return;
  }
  if (strcmp(verb, "SYNC") == 0) {
    if (*p) {
      sendErr(F("BAD_ARG"), "SYNC");
      return;
    }
    if (handlers_ && handlers_->sync) {
      handlers_->sync();
    }
    return;
  }
  if (strcmp(verb, "ALLOFF") == 0) {
    if (*p) {
      sendErr(F("BAD_ARG"), "ALLOFF");
      return;
    }
    if (handlers_ && handlers_->allOff) {
      handlers_->allOff();
    }
    return;
  }
  if (strcmp(verb, "HOME") == 0) {
    if (*p) {
      sendErr(F("BAD_ARG"), "HOME");
      return;
    }
    if (handlers_ && handlers_->home) {
      handlers_->home();
    }
    return;
  }
  if (strcmp(verb, "L") == 0 || strcmp(verb, "G") == 0) {
    const bool isLamp = (verb[0] == 'L');
    if (*p == '\0') {
      sendErr(F("BAD_ARG"), verb);
      return;
    }
    char *name = p;
    while (*p && *p != ' ') {
      p++;
    }
    if (*p != ' ') {
      sendErr(F("BAD_ARG"), verb);
      return;
    }
    *p++ = '\0';
    while (*p == ' ') {
      p++;
    }
    if (*p == '\0') {
      sendErr(F("BAD_ARG"), verb);
      return;
    }
    char *valTok = p;
    while (*p && *p != ' ') {
      p++;
    }
    if (*p == ' ') {
      *p++ = '\0';
      while (*p == ' ') {
        p++;
      }
      if (*p) {
        sendErr(F("BAD_ARG"), verb);
        return;
      }
    }
    if (!validName(name)) {
      sendErr(F("UNKNOWN_CONTROL"), name);
      return;
    }
    int value = 0;
    if (!parseIntToken(valTok, &value)) {
      sendErr(F("BAD_ARG"), verb);
      return;
    }
    const int vmax = isLamp ? 255 : 1000;
    if (value < 0 || value > vmax) {
      Serial.print(F("ERR RANGE "));
      Serial.print(name);
      Serial.print(' ');
      Serial.print(value);
      Serial.print('\n');
      return;
    }
    // In fail-safe, ignore output commands until the next WHO.
    if (failSafe_) {
      return;
    }
    bool ok = false;
    if (isLamp) {
      if (handlers_ && handlers_->setLamp) {
        ok = handlers_->setLamp(name, value);
      }
    } else {
      if (handlers_ && handlers_->setGauge) {
        ok = handlers_->setGauge(name, value);
      }
    }
    if (!ok) {
      sendErr(F("UNKNOWN_CONTROL"), name);
    }
    return;
  }

  sendErr(F("BAD_CMD"), verb);
}

void CabProtocol::onFailSafe() {
  failSafe_ = true;
  linked_ = false;
  if (handlers_ && handlers_->failSafe) {
    handlers_->failSafe();
  }
  sendLog(F("fail-safe: PC silent 3s, lamps off, gauges to 0"));
}

void CabProtocol::sendId() {
  Serial.print(F("ID "));
  Serial.print(module_);
  Serial.print(' ');
  if (fwVersion_) {
    Serial.print(fwVersion_);
  } else {
    Serial.print(F(CAB_FW_VERSION));
  }
  Serial.print(' ');
  Serial.print(CAB_PROTOCOL_VERSION);
  Serial.print('\n');
}

void CabProtocol::sendI(const char *name, int value) {
  Serial.print(F("I "));
  Serial.print(name);
  Serial.print(' ');
  Serial.print(value);
  Serial.print('\n');
}

void CabProtocol::sendI_P(const char *nameProgmem, int value) {
  Serial.print(F("I "));
  Serial.print(reinterpret_cast<const __FlashStringHelper *>(nameProgmem));
  Serial.print(' ');
  Serial.print(value);
  Serial.print('\n');
}

void CabProtocol::sendPong() {
  Serial.print(F("PONG\n"));
}

void CabProtocol::sendErr(const __FlashStringHelper *code) {
  Serial.print(F("ERR "));
  Serial.print(code);
  Serial.print('\n');
}

void CabProtocol::sendErr(const __FlashStringHelper *code, const char *detail) {
  Serial.print(F("ERR "));
  Serial.print(code);
  Serial.print(' ');
  Serial.print(detail);
  Serial.print('\n');
}

void CabProtocol::sendErr_P(const __FlashStringHelper *code,
                           const char *detailProgmem) {
  Serial.print(F("ERR "));
  Serial.print(code);
  Serial.print(' ');
  Serial.print(reinterpret_cast<const __FlashStringHelper *>(detailProgmem));
  Serial.print('\n');
}

void CabProtocol::sendLog(const __FlashStringHelper *text) {
  Serial.print(F("LOG "));
  Serial.print(text);
  Serial.print('\n');
}

bool CabProtocol::parseIntToken(const char *s, int *out) {
  if (!s || !*s) {
    return false;
  }
  const char *p = s;
  if (*p == '-') {
    p++;
    if (!*p) {
      return false;
    }
  }
  long acc = 0;
  const bool neg = (s[0] == '-');
  for (; *p; p++) {
    if (*p < '0' || *p > '9') {
      return false;
    }
    acc = acc * 10 + (*p - '0');
    if (acc > 100000L) {
      return false;
    }
  }
  *out = (int)(neg ? -acc : acc);
  return true;
}

bool CabProtocol::validName(const char *s) {
  uint8_t n = 0;
  if (!s || !*s) {
    return false;
  }
  for (const char *p = s; *p; p++, n++) {
    const char c = *p;
    const bool ok = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                    c == '_';
    if (!ok || n >= CAB_NAME_MAX) {
      return false;
    }
  }
  return true;
}
