// Everything that depends on how your bookmark is built: pins, buttons and how it
// notices that the book is open. Change this file and hardware.cpp, not the rest.
#pragma once

#include <Arduino.h>

// Buttons connect their pin to ground when pressed.
constexpr uint8_t PIN_UP = 32;
constexpr uint8_t PIN_DOWN = 33;
constexpr uint8_t PIN_SELECT = 25;

// 0: a switch, such as a reed switch with a magnet in the other cover. It connects
//    PIN_BOOK to ground while the book is closed.
// 1: a light sensor on PIN_BOOK (an ADC pin) that reads higher in the light.
#define BOOK_SENSOR_IS_LIGHT 0
constexpr uint8_t PIN_BOOK = 34;
constexpr int LIGHT_OPEN_ABOVE = 1200;
constexpr int LIGHT_CLOSED_BELOW = 700;

// How long the sensor must agree before it counts, so that turning a page or a
// shadow does not end a session.
constexpr uint32_t OPEN_AFTER_MS = 2000;
constexpr uint32_t CLOSED_AFTER_MS = 5000;

enum class Button { None, Up, Down, Select };

void hardwareBegin();

// The button pressed since the last call. Up and Down repeat while held.
Button readButton();

// Whether the book is open, steady for the times above.
bool bookIsOpen();
