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

Signing out closes access to the active partition but does not erase its saved
copy. The partition can be used again only after the same account signs in on
the same instance. Clearing browser site data removes all saved partitions;
an in-app deletion control is planned for a later milestone.

Offline data remains browser-managed cache, not a backup. The browser may evict
it, private-browsing modes may discard it, and clearing site data removes it.
Launching or reloading when the authentication scope cannot be established
still requires a connection: fully offline cold authentication is not supported.
General offline bootstrap, native SQLite feed application, book-catalog pull,
and broader conflict-aware mutation sync belong to later milestones. A library
cache resync preserves pending reading-progress writes and intake drafts,
including their operation and idempotency IDs.
