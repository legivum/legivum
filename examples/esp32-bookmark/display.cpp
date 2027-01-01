#include "display.h"

// 0: no display yet, the lines go to the serial monitor (115200 baud).
// 1: an OLED of 128 x 64 pixels with an SSD1306 on I2C. Needs the library "U8g2".
#define DISPLAY_KIND 0

#if DISPLAY_KIND == 1

#include <U8g2lib.h>

static U8G2_SSD1306_128X64_NONAME_F_HW_I2C screen(U8G2_R0);

void displayBegin() {
  screen.begin();
  screen.enableUTF8Print();
  // Has the Turkish letters. About 21 letters fit on a line.
  screen.setFont(u8g2_font_6x12_te);
}

void displayShow(const String (&lines)[DISPLAY_LINES], int marked) {
  screen.clearBuffer();
  for (size_t line = 0; line < DISPLAY_LINES; line++) {
    screen.setCursor(0, 12 + 16 * line);
    screen.print(static_cast<int>(line) == marked ? ">" : " ");
    screen.print(lines[line]);
  }
  screen.sendBuffer();
}

#else

void displayBegin() {}

void displayShow(const String (&lines)[DISPLAY_LINES], int marked) {
  Serial.println("----------------------");
  for (size_t line = 0; line < DISPLAY_LINES; line++) {
    Serial.print(static_cast<int>(line) == marked ? "> " : "  ");
    Serial.println(lines[line]);
  }
}

#endif
