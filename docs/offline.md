# PWA and offline behavior

Legivum's production web build includes an installable manifest and a service
worker. Installation is offered by supporting browsers on HTTPS origins and on
loopback addresses used for local evaluation.

For a browser PWA, service-worker installation requires HTTPS or a loopback
origin. The Android APK uses its packaged web origin; it can keep an
account/instance-partitioned local store while connected to a private-LAN HTTP
server only after the separate, explicit HTTP opt-in. Plain LAN HTTP in a
normal browser is not a secure context and is not an installable offline PWA.

The service worker caches only the versioned application shell and static build
assets. It does not cache API, authentication, setup, health, or OpenAPI
responses. Private library data is therefore never stored in the HTTP cache.

While an authenticated app session is open, successful library and book-list
pages are saved in IndexedDB. If the connection drops, the most recently saved
first page for that exact Legivum origin and account can be viewed as an
explicitly stale, read-only copy. Local storage is bounded to 100 library pages
and 500 book pages, with at most 100 summaries per page; the oldest pages are
evicted first. Reading-progress changes have a durable, account-partitioned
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
Launching or reloading after the authenticated session can no longer be
established still requires a connection. General offline bootstrap, server
change-feed pull, and conflict-aware mutation sync belong to later milestones.
