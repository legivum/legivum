// A bookmark for Legivum: choose a book with the buttons, open it and the reading
// timer starts, close it and the timer stops. README.md explains how to build it.

#include <Preferences.h>
#include <WiFi.h>
#include <time.h>

#include <vector>

#include "config.h"
#include "display.h"
#include "hardware.h"
#include "legivum.h"
#include "waiting.h"

constexpr uint32_t FETCH_EVERY_MS = 15UL * 60 * 1000;
constexpr uint32_t RETRY_EVERY_MS = 30UL * 1000;
constexpr uint32_t MESSAGE_MS = 4000;
// A book left open on the table. Legivum takes sessions of at most 24 hours.
constexpr int64_t LONGEST_SESSION_SECONDS = 6 * 3600;
// An opening shorter than this, timed without a connection, is not reading.
constexpr int64_t SHORTEST_SESSION_SECONDS = 60;

enum class Screen { List, Reading, Page };

Preferences memory;
std::vector<Book> books;
String chosenId;
String chosenTitle;
int chosenPage = 0;
size_t cursor = 0;
Screen screen = Screen::List;

// The session of the open book. Without `known` Legivum has not heard of it.
struct {
  bool running = false;
  bool known = false;
  String id;
  String bookId;
  time_t startedAt = 0;
} session;

bool wasOpen = false;
int page = 0;
uint32_t fetchedAt = 0;
uint32_t triedAt = 0;
bool fetchDue = true;
bool dirty = true;
String message;
uint32_t messageAt = 0;
int shownMinutes = -1;

bool due(uint32_t since, uint32_t every) { return millis() - since >= every; }

// The clock is right once it was set from the internet; it runs on while there is
// power. Without it a time would be invented, so none is sent.
bool clockIsSet() { return time(nullptr) > 1767225600; }

void say(const String& text) {
  message = text;
  messageAt = millis();
  dirty = true;
  Serial.println(text);
}

void explain(Answer answer) {
  if (answer == Answer::NoAccess) {
    say("Key does not work");
  } else if (answer == Answer::Refused) {
    say("Legivum said no");
  }
}

void saveSession() {
  memory.putBool("running", session.running);
  memory.putBool("known", session.known);
  memory.putString("session", session.id);
  memory.putString("sessionBook", session.bookId);
  memory.putLong64("startedAt", session.startedAt);
}

void loadMemory() {
  memory.begin("bookmark", false);
  chosenId = memory.getString("book", "");
  chosenTitle = memory.getString("title", "");
  session.running = memory.getBool("running", false);
  session.known = memory.getBool("known", false);
  session.id = memory.getString("session", "");
  session.bookId = memory.getString("sessionBook", "");
  session.startedAt = memory.getLong64("startedAt", 0);
  // The power went away while the book was open.
  if (session.running) {
    wasOpen = true;
    screen = Screen::Reading;
  }
}

void chooseBook() {
  if (cursor >= books.size()) {
    return;
  }
  const Book& book = books[cursor];
  if (!book.isBeingRead) {
    // Beginning a book is a change of your readings, which this key may not make.
    say("Begin it in Legivum");
    return;
  }
  chosenId = book.id;
  chosenTitle = book.title;
  chosenPage = book.page;
  memory.putString("book", chosenId);
  memory.putString("title", chosenTitle);
  say("Chosen");
}

void openBook() {
  session.running = true;
  session.known = false;
  session.id = "";
  session.bookId = chosenId;
  session.startedAt = clockIsSet() ? time(nullptr) : 0;
  Session started;
  const Answer answer = startSession(chosenId, started);
  if (answer == Answer::Done) {
    session.known = true;
    session.id = started.id;
    session.bookId = started.bookId;
    session.startedAt = started.startedAt;
  } else if (answer == Answer::Later && session.startedAt > 0) {
    session.id = newUuid();
    say("Offline, still timing");
  } else {
    session.running = false;
    if (answer == Answer::Later) {
      say("No time yet: connect");
    } else {
      explain(answer);
    }
  }
  saveSession();
  screen = session.running ? Screen::Reading : Screen::List;
  dirty = true;
}

// 0 when the time is not known.
void finishSession(time_t endedAt) {
  if (!session.running) {
    return;
  }
  // Also when the battery was empty for a while: nobody knows how long.
  if (endedAt > 0 && session.startedAt > 0) {
    endedAt = min<time_t>(endedAt, session.startedAt + LONGEST_SESSION_SECONDS);
  }
  bool kept = true;
  if (session.known) {
    // Just now: the server's own clock is the better one.
    const bool isNow = endedAt > 0 && time(nullptr) - endedAt < 5;
    const Answer answer = stopSession(session.id, isNow ? 0 : endedAt);
    if (answer == Answer::Later || answer == Answer::NoAccess) {
      kept = waitStop(session.id, endedAt);
    }
    explain(answer);
  } else if (endedAt == 0) {
    say("No time, not kept");
  } else if (endedAt - session.startedAt >= SHORTEST_SESSION_SECONDS) {
    kept = waitSession(session.id, session.bookId, session.startedAt, endedAt);
  }
  if (!kept) {
    say("Too much is waiting");
  }
  session.running = false;
  saveSession();
  // Sends at once what was only timed here, if the connection is back.
  triedAt = millis() - RETRY_EVERY_MS;
  fetchDue = true;
  dirty = true;
}

void closeBook() {
  const bool wasRunning = session.running;
  // Without a clock Legivum takes the time at which it hears of it.
  finishSession(clockIsSet() ? time(nullptr) : 0);
  page = chosenPage;
  screen = SEND_PAGE && wasRunning && chosenId.length() > 0 ? Screen::Page : Screen::List;
  dirty = true;
}

void sendPage() {
  screen = Screen::List;
  dirty = true;
  if (page < 1 || page == chosenPage) {
    return;
  }
  const Answer answer = recordPage(chosenId, page);
  if (answer == Answer::Later) {
    say(waitPage(chosenId, page) ? "Sent when online" : "Too much is waiting");
  } else if (answer == Answer::Done) {
    say("Page noted");
  } else {
    explain(answer);
    return;
  }
  chosenPage = page;
}

void handleButton(Button button) {
  if (button == Button::None) {
    return;
  }
  dirty = true;
  if (screen == Screen::Page) {
    if (button == Button::Select) {
      sendPage();
    } else {
      page = max(0, page + (button == Button::Up ? 1 : -1));
    }
  } else if (screen == Screen::List) {
    if (button == Button::Select) {
      chooseBook();
    } else if (button == Button::Down && cursor + 1 < books.size()) {
      cursor++;
    } else if (button == Button::Up && cursor > 0) {
      cursor--;
    }
  }
}

void talkToLegivum() {
  if (WiFi.status() != WL_CONNECTED || !due(triedAt, RETRY_EVERY_MS)) {
    return;
  }
  if (waitingCount() > 0) {
    triedAt = millis();
    explain(sendWaiting());
    dirty = true;
  } else if (!session.running && (fetchDue || due(fetchedAt, FETCH_EVERY_MS))) {
    triedAt = millis();
    const Answer answer = fetchBooks(books);
    explain(answer);
    if (answer != Answer::Done) {
      return;
    }
    fetchDue = false;
    fetchedAt = millis();
    cursor = 0;
    for (size_t i = 0; i < books.size(); i++) {
      if (books[i].isBeingRead && books[i].id == chosenId) {
        cursor = i;
        chosenPage = books[i].page;
      }
    }
    dirty = true;
  }
}

// Cuts between letters, never inside one.
String shorten(const String& text, size_t letters) {
  size_t end = 0;
  while (end < text.length() && letters-- > 0) {
    end++;
    while (end < text.length() && (text[end] & 0xC0) == 0x80) {
      end++;
    }
  }
  return text.substring(0, end);
}

void draw() {
  const int minutes =
      session.running && clockIsSet() ? static_cast<int>((time(nullptr) - session.startedAt) / 60) : 0;
  if (message.length() > 0 && due(messageAt, MESSAGE_MS)) {
    message = "";
    dirty = true;
  }
  if (!dirty && minutes == shownMinutes) {
    return;
  }
  dirty = false;
  shownMinutes = minutes;

  String lines[DISPLAY_LINES];
  int marked = -1;
  if (screen == Screen::List) {
    const size_t first = cursor > 1 ? cursor - 1 : 0;
    for (size_t line = 0; line < DISPLAY_LINES - 1 && first + line < books.size(); line++) {
      const Book& book = books[first + line];
      // * the chosen one, + one of the list of books to read
      const char* sign = book.isBeingRead ? (book.id == chosenId ? "*" : " ") : "+";
      lines[line] = sign + shorten(book.title, 19);
      if (first + line == cursor) {
        marked = line;
      }
    }
    if (books.empty()) {
      lines[0] = "No books yet";
    }
  } else if (screen == Screen::Reading) {
    lines[0] = shorten(session.bookId.length() == 0      ? String("Reading")
                       : session.bookId == chosenId ? chosenTitle
                                                    : String("Another book"),
                       20);
    lines[1] = String(minutes) + " min";
  } else {
    lines[0] = shorten(chosenTitle, 20);
    lines[1] = "Page " + String(page);
    lines[2] = "Select to note it";
  }
  String& status = lines[DISPLAY_LINES - 1];
  if (message.length() > 0) {
    status = message;
  } else if (waitingCount() > 0) {
    status = String(waitingCount()) + " waiting to be sent";
  } else if (WiFi.status() != WL_CONNECTED) {
    status = "Offline";
  }
  displayShow(lines, marked);
}

void setup() {
  Serial.begin(115200);
  hardwareBegin();
  displayBegin();
  waitingBegin();
  loadMemory();
  if (!legivumBegin()) {
    say("Address needs https");
  }
  WiFi.mode(WIFI_STA);
  WiFi.setAutoReconnect(true);
  WiFi.begin(WIFI_NAME, WIFI_PASSWORD);
  // UTC; Legivum knows your time zone.
  configTime(0, 0, "pool.ntp.org", "time.google.com");
  triedAt = millis() - RETRY_EVERY_MS;
  // A moment for the Wi-Fi and the clock, in case the book is open already.
  for (int i = 0; i < 50 && !(WiFi.status() == WL_CONNECTED && clockIsSet()); i++) {
    delay(100);
  }
}

void loop() {
  const bool open = bookIsOpen();
  if (open && !wasOpen) {
    wasOpen = true;
    openBook();
  } else if (!open && wasOpen) {
    wasOpen = false;
    closeBook();
  } else if (session.running && clockIsSet() && session.startedAt > 0 &&
             time(nullptr) - session.startedAt > LONGEST_SESSION_SECONDS) {
    finishSession(session.startedAt + LONGEST_SESSION_SECONDS);
    screen = Screen::List;
    say("Stopped after 6 h");
  }
  handleButton(readButton());
  talkToLegivum();
  draw();
  delay(10);
}
