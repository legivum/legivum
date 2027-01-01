// The screen, as four lines of text. Replace display.cpp for your own display.
#pragma once

#include <Arduino.h>

constexpr size_t DISPLAY_LINES = 4;

void displayBegin();

// Shows the lines; the one with the number `marked` is the chosen one (-1: none).
// Called only when something changed, which suits electronic paper.
void displayShow(const String (&lines)[DISPLAY_LINES], int marked);
