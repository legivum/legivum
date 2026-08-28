# PWA and offline behavior

Legivum's production web build includes an installable manifest and a service
worker. Installation is offered by supporting browsers on HTTPS origins and on
loopback addresses used for local evaluation.

Local offline storage also requires HTTPS or a loopback origin. A self-hosted
instance opened over plain HTTP on a LAN address remains usable online, but is
not eligible for this offline feature.

The service worker caches only the versioned application shell and static build
assets. It does not cache API, authentication, setup, health, or OpenAPI
responses. Private library data is therefore never stored in the HTTP cache.

While an authenticated app session is open, successful library and book-list
pages are saved in IndexedDB. If the connection drops, the most recently saved
first page for that exact Legivum origin and account can be viewed as an
explicitly stale, read-only copy. Local storage is bounded to 100 library pages
and 500 book pages, with at most 100 summaries per page; the oldest pages are
evicted first. Creating or editing libraries and books, opening uncached copy
details, reading actions, search, pagination beyond the visible saved page, and
queued offline changes are not supported yet.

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
established still requires a connection; full offline bootstrap and mutation
sync belong to later milestones.
