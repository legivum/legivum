#include "waiting.h"

#include <Preferences.h>

namespace {

constexpr size_t ROOM = 24;
// Two starts this close together for one book are the same opening of the book.
constexpr int64_t SAME_START_SECONDS = 120;

Preferences store;
WaitingItem items[ROOM];
size_t count = 0;

void save() {
  if (count == 0) {
    store.remove("items");
  } else {
    store.putBytes("items", items, count * sizeof(WaitingItem));
  }
}

bool add(const WaitingItem& item) {
  if (count == ROOM) {
    return false;
  }
  items[count++] = item;
  save();
  return true;
}

void removeFirst() {
  count--;
  memmove(items, items + 1, count * sizeof(WaitingItem));
  save();
}

// The answer to a start can get lost after Legivum began the timer. Then that
// timer is stopped at the right time, and the same reading is not recorded twice.
Answer sendSession(const WaitingItem& item) {
  Session running;
  const Answer looked = fetchRunningSession(running);
  if (looked != Answer::Done) {
    return looked;
  }
  const int64_t apart = running.startedAt - item.startedAt;
  if (running.id.length() > 0 && running.bookId == item.bookId && apart >= -SAME_START_SECONDS &&
      apart <= SAME_START_SECONDS) {
    return stopSession(running.id, max<int64_t>(item.endedAt, running.startedAt + 1));
  }
  return recordSession(item.sessionId, item.bookId, item.startedAt, item.endedAt);
}

Answer sendOne(const WaitingItem& item) {
  switch (item.kind) {
    case WaitingKind::Stop:
      return stopSession(item.sessionId, item.endedAt);
    case WaitingKind::Session:
      return sendSession(item);
    default:
      return recordPage(item.bookId, item.page);
  }
}

}  // namespace

void waitingBegin() {
  store.begin("waiting", false);
  const size_t bytes = store.getBytesLength("items");
  // Another size comes from another version of this program.
  if (bytes > 0 && bytes <= sizeof items && bytes % sizeof(WaitingItem) == 0) {
    store.getBytes("items", items, bytes);
    count = bytes / sizeof(WaitingItem);
  }
}

size_t waitingCount() { return count; }

bool waitStop(const String& sessionId, time_t endedAt) {
  WaitingItem item{};
  item.kind = WaitingKind::Stop;
  strlcpy(item.sessionId, sessionId.c_str(), sizeof item.sessionId);
  item.endedAt = endedAt;
  return add(item);
}

bool waitSession(const String& sessionId, const String& bookId, time_t startedAt, time_t endedAt) {
  WaitingItem item{};
  item.kind = WaitingKind::Session;
  strlcpy(item.sessionId, sessionId.c_str(), sizeof item.sessionId);
  strlcpy(item.bookId, bookId.c_str(), sizeof item.bookId);
  item.startedAt = startedAt;
  item.endedAt = endedAt;
  return add(item);
}

bool waitPage(const String& bookId, int page) {
  WaitingItem item{};
  item.kind = WaitingKind::Page;
  strlcpy(item.bookId, bookId.c_str(), sizeof item.bookId);
  item.page = page;
  return add(item);
}

Answer sendWaiting() {
  bool refused = false;
  while (count > 0) {
    const Answer answer = sendOne(items[0]);
    if (answer == Answer::Later || answer == Answer::NoAccess) {
      return answer;
    }
    refused = refused || answer == Answer::Refused;
    removeFirst();
  }
  return refused ? Answer::Refused : Answer::Done;
}
