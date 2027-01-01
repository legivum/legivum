#include "hardware.h"

namespace {

constexpr uint32_t DEBOUNCE_MS = 30;
constexpr uint32_t REPEAT_AFTER_MS = 500;
constexpr uint32_t REPEAT_EVERY_MS = 80;

struct ButtonState {
  uint8_t pin;
  Button button;
  bool repeats;
  bool down = false;
  uint32_t changedAt = 0;
  uint32_t firedAt = 0;
};

ButtonState buttons[] = {
    {PIN_UP, Button::Up, true},
    {PIN_DOWN, Button::Down, true},
    {PIN_SELECT, Button::Select, false},
};

bool isOpen = false;
bool candidate = false;
uint32_t candidateSince = 0;

bool sensorSaysOpen() {
#if BOOK_SENSOR_IS_LIGHT
  const int light = analogRead(PIN_BOOK);
  // Between the two limits it stays what it was.
  return light > LIGHT_OPEN_ABOVE || (light >= LIGHT_CLOSED_BELOW && candidate);
#else
  return digitalRead(PIN_BOOK) == HIGH;
#endif
}

}  // namespace

void hardwareBegin() {
  for (const ButtonState& state : buttons) {
    pinMode(state.pin, INPUT_PULLUP);
  }
#if BOOK_SENSOR_IS_LIGHT
  pinMode(PIN_BOOK, INPUT);
#else
  // Pins 34 to 39 of the first ESP32 have no pull-up of their own: add a resistor
  // of 10 kOhm from PIN_BOOK to 3.3 V there.
  pinMode(PIN_BOOK, PIN_BOOK >= 34 ? INPUT : INPUT_PULLUP);
#endif
  // As it is now: after a restart an open book goes on, it does not open anew.
  isOpen = candidate = sensorSaysOpen();
  candidateSince = millis();
}

Button readButton() {
  const uint32_t now = millis();
  for (ButtonState& state : buttons) {
    const bool down = digitalRead(state.pin) == LOW;
    if (down != state.down) {
      if (now - state.changedAt < DEBOUNCE_MS) {
        continue;
      }
      state.down = down;
      state.changedAt = now;
      if (down) {
        state.firedAt = now;
        return state.button;
      }
    } else if (down && state.repeats && now - state.changedAt > REPEAT_AFTER_MS &&
               now - state.firedAt > REPEAT_EVERY_MS) {
      state.firedAt = now;
      return state.button;
    }
  }
  return Button::None;
}

bool bookIsOpen() {
  const bool seen = sensorSaysOpen();
  if (seen != candidate) {
    candidate = seen;
    candidateSince = millis();
  } else if (seen != isOpen && millis() - candidateSince >= (seen ? OPEN_AFTER_MS : CLOSED_AFTER_MS)) {
    isOpen = seen;
  }
  return isOpen;
}
