# A bookmark for Legivum with an ESP32

Choose a book with the buttons. When you open the book, the reading timer starts;
when you close it, the timer stops. If you like, the bookmark then asks for the page.

It is an example to build on. It was compiled for an ESP32 and an ESP32-C3, but not
yet run on a real device, and it does not save battery yet: it stays awake and keeps
the Wi-Fi on.

## What it does

- Shows the books you are reading first, then your list of books to read, marked
  with `+`. A book of that list can be timed once you have begun it in Legivum.
- Starts and stops the timer. If the timer runs already, from your phone for example,
  it takes that one over, and closing the book stops it.
- Keeps timing without a connection. What could not be sent waits in flash, up to 24
  entries, and is sent in order later. Each entry can be sent twice without being
  recorded twice.
- Needs the internet once after it gets power, to set its clock. Without the right
  time it says so and records nothing, instead of inventing a time.
- Stops after 6 hours, in case the book was left open. Openings of less than a minute
  without a connection are not kept.
- Speaks HTTPS and checks the certificate against the public authorities that come
  with the ESP32 core, or against your own.

## What you need

- An ESP32 board, three buttons, and something that notices the open book: a reed
  switch with a magnet, or a light sensor
- The Arduino IDE with the boards package "esp32" by Espressif, version 3. No other
  library is needed without a display.

| Part                              | Pin (change it in `hardware.h`)                              |
| --------------------------------- | ------------------------------------------------------------ |
| Button up, down, select           | 32, 33, 25, each to ground                                   |
| Reed switch, closed with the book | 34 to ground, and 10 kΩ from 34 to 3.3 V                     |
| or a light sensor                 | 34; set `BOOK_SENSOR_IS_LIGHT` to 1 and the two light limits |

The pins are for the first ESP32. Other boards, such as the C3, have other numbers.

## Set it up

1. In Legivum open the account menu, **Assistants**, **Create key**, and choose
   **Bookmark**. To note the page too, also set **Readings and ratings** to
   **Change**.
2. Copy `config.example.h` to `config.h`, and write your Wi-Fi, the address and the
   key into it. Git ignores `config.h`.
3. Open `esp32-bookmark.ino` in the Arduino IDE, choose your board and upload.
4. Open the serial monitor at 115200 baud. Until you connect a display, the four
   lines of the screen appear there.

A key lasts 365 days at most. When the bookmark says "Key does not work", create a
new one and upload again.

## A display

`display.cpp` is the only file that knows the display. Set `DISPLAY_KIND` to 1 for a
small OLED with an SSD1306, and install the library "U8g2". That part was not
compiled or tried. For any other display, fill in the two functions: they get four
short lines, and only when something changed.

## Keep it safe

Somebody who holds the bookmark can read the key and your Wi-Fi password out of its
flash. Until you choose **Revoke** in Legivum, the key shows them what you read and
have read, with your ratings, and your list of books to read, and lets them run the
timer and add sessions. It does not show your notes, cannot change or delete a book,
and does not reach your account.
