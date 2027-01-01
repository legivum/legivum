// The few requests the bookmark makes. See docs/api.md.
#pragma once

#include <Arduino.h>

#include <vector>

enum class Answer {
  Done,
  // No connection, a busy server or a limit: the same request may work later.
  Later,
  // The key ended, was revoked or lacks a permission.
  NoAccess,
  // Legivum understood the request and said no. Asking again does not help.
  Refused,
};

struct Book {
  // Empty for a book of the list that is in no library.
  String id;
  String title;
  bool isBeingRead = false;
  int page = 0;
};

struct Session {
  String id;
  String bookId;
  time_t startedAt = 0;
};

// Trusts what config.h says. False when the address may not be used.
bool legivumBegin();

// Books being read first, then the list of books to read.
Answer fetchBooks(std::vector<Book>& books);

// Leaves the id empty when no timer runs.
Answer fetchRunningSession(Session& session);

// Gives the session that runs afterwards, which may be one started elsewhere.
Answer startSession(const String& bookId, Session& session);

// With 0 the server takes the time of the request.
Answer stopSession(const String& sessionId, time_t endedAt);

Answer recordSession(const String& sessionId, const String& bookId, time_t startedAt, time_t endedAt);

Answer recordPage(const String& bookId, int page);

String newUuid();
