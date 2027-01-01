// What could not be sent yet. It is kept in flash, so an empty battery does not
// lose it, and sent in order once there is a connection.
#pragma once

#include <Arduino.h>

#include "legivum.h"

enum class WaitingKind : uint8_t { Stop, Session, Page };

struct WaitingItem {
  WaitingKind kind;
  char sessionId[37];
  char bookId[37];
  int32_t page;
  int64_t startedAt;
  int64_t endedAt;
};

void waitingBegin();

size_t waitingCount();

// False when there is no room left: the item is not kept.
bool waitStop(const String& sessionId, time_t endedAt);
bool waitSession(const String& sessionId, const String& bookId, time_t startedAt, time_t endedAt);
bool waitPage(const String& bookId, int page);

// Sends what waits until something has to wait again. Refused: at least one item
// was not accepted and is gone.
Answer sendWaiting();
