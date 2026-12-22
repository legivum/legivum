# PWA and offline behavior

Legivum's production web build includes an installable manifest and a service
worker. Installation is offered by supporting browsers on HTTPS origins and on
loopback addresses used for local evaluation.

For a browser PWA, service-worker installation requires HTTPS or a loopback
origin. The Android APK uses its packaged web origin; it can keep an
account/instance-partitioned local store while connected to a private-LAN HTTP
server only after the separate, explicit HTTP opt-in. Plain LAN HTTP in a
normal browser is not a secure context and is not an installable offline PWA.

The Android APK does not use the service worker: its files are already
packaged, and a worker would answer the first launch after an update with the
previous shell. The app unregisters any worker left by an older build and
deletes that worker's caches; the IndexedDB library store is unaffected.

In browsers, the service worker caches only the versioned application shell and
static build assets. It does not cache API, authentication, setup, health, or OpenAPI
responses. Private library data is therefore never stored in the HTTP cache.

While an authenticated app session is open, the client synchronizes library
membership and metadata into IndexedDB and saves visited book-list pages.
Library metadata becomes readable offline after the baseline and mandatory
catch-up finish. Offline access requires current membership and the server's
unexpired access lease. Removal or observed expiry closes mounted offline
views and removal deletes that library's book cache.

An offline library list shows at most 100 summaries without pagination. The
visited book cache keeps at most 500 pages of 100 summaries, evicting the oldest
pages first. A missing or expired saved copy uses the existing offline empty
state. See [library sync](library-sync.md) for durable cursor resume, retries,
clock checks and self-hosted lease settings. Reading-progress changes have a durable, account-partitioned
outbox and can be queued for later delivery. Book-intake review drafts are also
stored locally until submitted. These are not a general offline write API:
creating or editing libraries, uncached copy details, search, and pagination
beyond the visible saved page still require the server; adding a reviewed book
requires a connection.

Each local database is partitioned by normalized instance origin and account
ID. Credentials, CSRF values, passwords, invitation links, and setup tokens are
not written to it. Signing into another account or opening another instance
does not expose the previous partition.

## Opening the web app without a connection

A browser that has shown your libraries before can open them again without a
connection. The app starts from the saved copy only when all of these hold:

- the server confirmed your session on this device earlier and you have not
  signed out since;
- your libraries finished downloading at least once;
- the server's access lease has not ended, and the device clock was not set
  back.

A banner then says that you are looking at the saved copy. You can read it and
save reading progress and book drafts; nothing is sent until the server has
confirmed the session again, which the app keeps trying. If the server answers
that the session is no longer valid, the app closes it and keeps the saved
copy. When the lease ends, the app closes the copy too.

This needs a browser that can list its databases (`indexedDB.databases()`);
others show the connection error as before. An offline reload of the `/login`
address itself is not supported; open `/` instead. The Android app does not
start offline yet.

## Signing out

Signing out closes access to the active partition but does not erase its saved
copy. The partition can be used again only after the same account signs in on
the same instance.

Signing out works without a connection. The device signs out at once; the
server session is closed when the connection is back. Until then nobody can
sign in in that browser, because a delayed sign-out could otherwise end the new
session. If the server stays unreachable for good, clear the site's data in the
browser: that also removes the session cookie.

## Deleting your data from a device

On a shared device, choose **Delete my data on this device** in the account
menu and then sign out. Do it in this order: the action is available only while
you are signed in. It deletes the saved libraries, books and drafts of your
account in that browser, and tells you first how many changes the server has
not received. Your data on the server is not affected.

Without a connection, deleting also closes the app on that device until the
connection is back. Otherwise you stay signed in, but the app does not download the copy again and cannot
save reading progress or drafts until you sign in again. If another Legivum tab
still uses the data, deletion finishes when that tab closes; the banner says so
until then.

Clearing browser site data removes the saved partitions of every account.

## Limits to know about

- The browser stores your user name and account ID with the saved copy, without
  encryption. Anyone who can use your browser profile can read the copy until
  you delete it. Credentials are never stored there.
- A tab still running a version from before this feature does not know about
  offline sign-out or deletion. Reload old tabs after an update.
- On plain HTTP, or in browsers without Web Locks, tabs cannot coordinate
  signing in and out. Avoid doing both at the same time in two tabs there.

Offline data remains browser-managed cache, not a backup. The browser may evict
it, private-browsing modes may discard it, and clearing site data removes it.
Native SQLite feed application, book-catalog pull, and broader conflict-aware
mutation sync belong to later milestones. A library cache resync preserves
pending reading-progress writes and intake drafts, including their operation
and idempotency IDs.
