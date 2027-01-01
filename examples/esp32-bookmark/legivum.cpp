#include "legivum.h"

#include <HTTPClient.h>
#include <NetworkClientSecure.h>
#include <WiFi.h>
#include <cJSON.h>
#include <esp_random.h>
#include <time.h>

#include <memory>

#include "config.h"

// The public authorities that come with the ESP32 core.
extern const uint8_t bundleStart[] asm("_binary_x509_crt_bundle_start");
extern const uint8_t bundleEnd[] asm("_binary_x509_crt_bundle_end");

namespace {

constexpr int TIMEOUT_MS = 8000;
constexpr int MAXIMUM_ANSWER_BYTES = 48 * 1024;
const String ROOT = String(LEGIVUM_ADDRESS) + "/api/v1/programs";

NetworkClientSecure secure;
NetworkClient plain;
bool usable = false;
uint32_t silentUntil = 0;

using Json = std::unique_ptr<cJSON, decltype(&cJSON_Delete)>;

Json parse(const String& text) { return Json(cJSON_Parse(text.c_str()), cJSON_Delete); }

String textOf(const cJSON* object, const char* name) {
  const cJSON* value = cJSON_GetObjectItemCaseSensitive(object, name);
  return cJSON_IsString(value) ? String(value->valuestring) : String();
}

String isoTime(time_t moment) {
  tm parts;
  gmtime_r(&moment, &parts);
  char text[24];
  strftime(text, sizeof text, "%Y-%m-%dT%H:%M:%SZ", &parts);
  return text;
}

// Times arrive in UTC, such as 2027-01-01T18:30:00.123+00:00.
time_t readTime(const String& text) {
  int year, month, day, hour, minute, second;
  if (sscanf(text.c_str(), "%d-%d-%dT%d:%d:%d", &year, &month, &day, &hour, &minute, &second) != 6) {
    return 0;
  }
  // Days since 1970, counted from March so that the leap day comes last.
  const int y = month > 2 ? year : year - 1;
  const int m = month > 2 ? month - 3 : month + 9;
  const long days = 365L * y + y / 4 - y / 100 + y / 400 + (153 * m + 2) / 5 + day - 1 - 719468L;
  return static_cast<time_t>(days) * 86400 + hour * 3600 + minute * 60 + second;
}

Answer send(const char* method, const String& path, const String& body, String& answer) {
  if (!usable || WiFi.status() != WL_CONNECTED ||
      (silentUntil != 0 && static_cast<int32_t>(silentUntil - millis()) > 0)) {
    return Answer::Later;
  }
  silentUntil = 0;

  HTTPClient http;
  const String address = ROOT + path;
  const bool begun = address.startsWith("https://") ? http.begin(secure, address) : http.begin(plain, address);
  if (!begun) {
    return Answer::Later;
  }
  // A redirect is not followed: the key goes to the address you wrote, nowhere else.
  http.setFollowRedirects(HTTPC_DISABLE_FOLLOW_REDIRECTS);
  http.setConnectTimeout(TIMEOUT_MS);
  http.setTimeout(TIMEOUT_MS);
  const char* wanted[] = {"Retry-After"};
  http.collectHeaders(wanted, 1);
  http.addHeader("Authorization", "Bearer " LEGIVUM_KEY);
  if (body.length() > 0) {
    http.addHeader("Content-Type", "application/json");
  }
  const int status = http.sendRequest(method, body);
  Serial.printf("%s %s: %d\n", method, path.c_str(), status);
  if (status > 0 && http.getSize() <= MAXIMUM_ANSWER_BYTES) {
    answer = http.getString();
  }
  const long wait = http.header("Retry-After").toInt();
  http.end();

  if (status >= 200 && status < 300) {
    return Answer::Done;
  }
  if (status == 401 || status == 403) {
    return Answer::NoAccess;
  }
  if (status == 429) {
    silentUntil = millis() + 1000UL * constrain(wait, 1L, 3600L);
    return Answer::Later;
  }
  // Somebody changed the same thing in this moment.
  if (status == 409 && answer.indexOf("changed_meanwhile") >= 0) {
    return Answer::Later;
  }
  return status >= 400 && status < 500 && status != 408 ? Answer::Refused : Answer::Later;
}

Answer post(const String& path, cJSON* body, String& answer) {
  Json owned(body, cJSON_Delete);
  char* text = cJSON_PrintUnformatted(body);
  const String content(text);
  cJSON_free(text);
  return send("POST", path, content, answer);
}

Session readSession(const cJSON* value) {
  Session session;
  if (cJSON_IsObject(value)) {
    session.id = textOf(value, "sessionId");
    session.bookId = textOf(value, "bookId");
    session.startedAt = readTime(textOf(value, "startedAt"));
  }
  return session;
}

}  // namespace

bool legivumBegin() {
  const String address = LEGIVUM_ADDRESS;
  usable = address.startsWith("https://") || (ALLOW_PLAIN_HTTP && address.startsWith("http://"));
#ifdef LEGIVUM_ROOT_CERTIFICATE
  secure.setCACert(LEGIVUM_ROOT_CERTIFICATE);
#else
  secure.setCACertBundle(bundleStart, bundleEnd - bundleStart);
#endif
  return usable;
}

Answer fetchBooks(std::vector<Book>& books) {
  String text;
  Answer answer = send("GET", "/readings", "", text);
  if (answer != Answer::Done) {
    return answer;
  }
  std::vector<Book> found;
  const Json readings = parse(text);
  const cJSON* item;
  cJSON_ArrayForEach(item, cJSON_GetObjectItemCaseSensitive(readings.get(), "items")) {
    Book book{textOf(item, "bookId"), textOf(item, "title"), true};
    const cJSON* progress = cJSON_GetObjectItemCaseSensitive(item, "progress");
    if (textOf(progress, "unit") == "Page") {
      const cJSON* value = cJSON_GetObjectItemCaseSensitive(progress, "value");
      book.page = cJSON_IsNumber(value) ? value->valueint : 0;
    }
    // A book that is in no library any more cannot be named to the timer.
    if (book.id.length() > 0) {
      found.push_back(book);
    }
  }

  answer = send("GET", "/to-read?limit=20", "", text);
  if (answer != Answer::Done) {
    return answer;
  }
  const Json toRead = parse(text);
  cJSON_ArrayForEach(item, cJSON_GetObjectItemCaseSensitive(toRead.get(), "items")) {
    if (!cJSON_IsTrue(cJSON_GetObjectItemCaseSensitive(item, "readingNow"))) {
      found.push_back({textOf(item, "bookId"), textOf(item, "title"), false});
    }
  }
  books.swap(found);
  return Answer::Done;
}

Answer fetchRunningSession(Session& session) {
  String text;
  const Answer answer = send("GET", "/session", "", text);
  if (answer == Answer::Done) {
    session = readSession(cJSON_GetObjectItemCaseSensitive(parse(text).get(), "session"));
  }
  return answer;
}

Answer startSession(const String& bookId, Session& session) {
  cJSON* body = cJSON_CreateObject();
  if (bookId.length() > 0) {
    cJSON_AddStringToObject(body, "bookId", bookId.c_str());
  }
  String text;
  const Answer answer = post("/session/start", body, text);
  if (answer == Answer::Done) {
    const Json read = parse(text);
    session = readSession(cJSON_GetObjectItemCaseSensitive(read.get(), "session"));
    return session.id.length() > 0 ? Answer::Done : Answer::Later;
  }
  return answer;
}

Answer stopSession(const String& sessionId, time_t endedAt) {
  cJSON* body = cJSON_CreateObject();
  cJSON_AddStringToObject(body, "sessionId", sessionId.c_str());
  if (endedAt > 0) {
    cJSON_AddStringToObject(body, "endedAt", isoTime(endedAt).c_str());
  }
  String text;
  return post("/session/stop", body, text);
}

Answer recordSession(const String& sessionId, const String& bookId, time_t startedAt, time_t endedAt) {
  cJSON* body = cJSON_CreateObject();
  cJSON_AddStringToObject(body, "sessionId", sessionId.c_str());
  if (bookId.length() > 0) {
    cJSON_AddStringToObject(body, "bookId", bookId.c_str());
  }
  cJSON_AddStringToObject(body, "startedAt", isoTime(startedAt).c_str());
  cJSON_AddStringToObject(body, "endedAt", isoTime(endedAt).c_str());
  String text;
  return post("/sessions", body, text);
}

Answer recordPage(const String& bookId, int page) {
  cJSON* body = cJSON_CreateObject();
  cJSON_AddNumberToObject(body, "page", page);
  String text;
  return post("/books/" + bookId + "/progress", body, text);
}

String newUuid() {
  uint8_t bytes[16];
  esp_fill_random(bytes, sizeof bytes);
  bytes[6] = (bytes[6] & 0x0F) | 0x40;
  bytes[8] = (bytes[8] & 0x3F) | 0x80;
  char text[37];
  char* out = text;
  for (int i = 0; i < 16; i++) {
    if (i == 4 || i == 6 || i == 8 || i == 10) {
      *out++ = '-';
    }
    out += snprintf(out, 3, "%02x", bytes[i]);
  }
  return text;
}
