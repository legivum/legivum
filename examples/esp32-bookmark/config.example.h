// Copy this file to config.h and fill it in. Git ignores config.h: it holds your
// Wi-Fi password and your key, so never share it or a program built with it.
#pragma once

#define WIFI_NAME "your network"
#define WIFI_PASSWORD "your password"

// The address of your Legivum, without a slash at the end.
#define LEGIVUM_ADDRESS "https://books.example.org"

// From Legivum: account menu > Assistants > Create key > Bookmark.
#define LEGIVUM_KEY "legivum_key_..."

// 1 asks for the page when you close the book. The key then also needs
// "Readings and ratings" set to Change.
#define SEND_PAGE 0

// Only for a Legivum with a certificate of your own authority: its root
// certificate. Leave it out and the usual public authorities are trusted.
/*
#define LEGIVUM_ROOT_CERTIFICATE \
  "-----BEGIN CERTIFICATE-----\n" \
  "...\n" \
  "-----END CERTIFICATE-----\n"
*/

// Only for an address that begins with http:// in your own home network. Anybody
// in that network can then read the key as it passes.
#define ALLOW_PLAIN_HTTP 0
