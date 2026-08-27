# PWA and offline behavior

Legivum's production web build includes an installable manifest and a service
worker. Installation is offered by supporting browsers on HTTPS origins and on
loopback addresses used for local evaluation.

The service worker caches only the versioned application shell and static build
assets. It does not cache API, authentication, setup, health, or OpenAPI
responses. Private library data is therefore never stored in the HTTP cache.

While an authenticated app session is open, successful library and book-list
pages are saved in IndexedDB. If the connection drops, previously visited pages
for that exact Legivum origin and account can be viewed as an explicitly stale,
read-only copy. Creating or editing libraries and books, opening uncached copy
details, reading actions, search, and queued offline changes are not supported
yet.

Each local database is partitioned by normalized instance origin and account
ID. Credentials, CSRF values, passwords, invitation links, and setup tokens are
not written to it. Signing into another account or opening another instance
does not expose the previous partition.

Offline data remains browser-managed cache, not a backup. The browser may evict
it, private-browsing modes may discard it, and clearing site data removes it.
Launching or reloading after the authenticated session can no longer be
established still requires a connection; full offline bootstrap and mutation
sync belong to later milestones.
