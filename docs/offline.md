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
membership and metadata into IndexedDB. Once those are in step it also saves
the whole book list of each library, active and archived, and renews a list
that is older than 15 minutes. A download that breaks off leaves the former
list in place. Pages visited since then are added to it.
Library metadata becomes readable offline after the baseline and mandatory
catch-up finish. Offline access requires current membership and the server's
unexpired access lease. Removal or observed expiry closes mounted offline
views and removal deletes that library's book cache.

An offline library list shows at most 100 summaries without pagination. A
saved book list holds at most 10,000 books, newest first; the cache of visited
pages keeps at most 500 pages, evicting the oldest first. Search looks through
the saved lists by title, subtitle, contributor and ISBN, and can be narrowed to
a library or to archived books. Reading states, locations and categories are not saved. A missing or expired saved copy uses the existing offline empty
state. See [library sync](library-sync.md) for durable cursor resume, retries,
clock checks and self-hosted lease settings.

Readings also work without a connection: progress, their status, the timer and its
sessions. Legivum keeps the readings that are not finished, with everything about them,
and the list of the others. A change is made on the device first and sent when the server
answers, without a word about it. **Sync** in the account menu shows what waits and when this
device was last in step. If the same was changed elsewhere
meanwhile, the app asks which one stays; if the server refuses a change, it says so. See
[one layer](one-layer.md) for how this works.

So do your ratings, notes, the list of books to read and the goal for a year. All notes
are kept, so that you can also search them on the way. A book of which the device knows
neither a reading nor an entry of the list needs a connection to be rated or written on;
so does starting to read it.

![Without a connection: a reading with the sign in the header, what the sign says, the page of a book that needs a connection, and the sync window](images/one-layer.webp)

![Without a connection: a note, and the list of books to read with a goal](images/personal-layer.webp)

Book-intake review drafts are also stored locally until submitted. Creating or editing
libraries and books and the page of a single book still require the server; adding a
reviewed book requires a connection. These pages say so and open by themselves when the
connection is back.

Each local database is partitioned by normalized instance origin and account
ID. Credentials, CSRF values, passwords, invitation links, and setup tokens are
not written to it. Signing into another account or opening another instance
does not expose the previous partition.

## Cover pictures

Photos of covers and spines are kept on the device as well. A page shows the copy
it has at once and asks the server only whether there is a newer one. After the
book lists are saved, the photos that are missing are fetched one after another,
except over mobile data or when the browser asks to save data. Pages somebody
opens fetch theirs in any case.

The copies follow the rules of the book lists: they open only for the account
they were saved for, while its access lease is valid, and they go when the account
leaves the library or deletes its data on the device. At most 200 MB are kept; the
photos not looked at for longest make room. Like everything here they are not
encrypted.

## Opening Legivum without a connection

A browser or an Android app that has shown your libraries before can open them again without a
connection. The app starts from the saved copy only when all of these hold:

- the server confirmed your session on this device earlier and you have not
  signed out since;
- your libraries finished downloading at least once;
- the server's access lease has not ended, and the device clock was not set
  back.

A small sign in the header then says that you are offline; touch it to see what works. You
can look at the saved copy and go on reading, with the timer too, and save book drafts; nothing is sent until the server has
confirmed the session again, which the app keeps trying. If the server answers
that the session is no longer valid, the app closes it and keeps the saved
copy. When the lease ends, the app closes the copy too.

This needs a browser that can list its databases (`indexedDB.databases()`);
others show the connection error as before. An offline reload of the `/login`
address itself is not supported; open `/` instead.

The Android app follows the same rules. It waits at most eight seconds for the
server, then opens the saved copy and keeps asking. It also opens the copy when
something in front of the server, such as a tunnel, answers that the server is
away. If the server has ended the session, or the phone cannot read its stored
sign-in, the copy stays closed.

## Signing out

In the Android app, signing out removes the sign-in from the phone at once,
with or without a connection, and the saved copy can no longer be opened. The
server is told when it can be reached at that moment; otherwise the session
there ends on its own after 30 days. The rest of this section is about browsers.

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
account on that device, and tells you first how many changes the server has
not received. Your data on the server is not affected.

Without a connection, deleting also closes the app on that device until the
connection is back. Otherwise you stay signed in, but the app does not download
the copy again and cannot keep changes or drafts until you sign in again. If another Legivum tab still uses the data, deletion finishes when that
tab closes; the banner says so until then.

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
Native SQLite feed application, incremental book-catalog pull, and broader conflict-aware
mutation sync for books belong to later milestones. A library cache resync preserves
waiting changes and intake drafts, including their operation
and idempotency IDs.
