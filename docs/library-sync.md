# Library sync

`GET /api/v1/sync/libraries` returns libraries for the authenticated account.
Use a browser session cookie or a native Bearer token with `legivum.api` and
an active device session. Instance administration and public profile visibility
do not bypass membership. Responses, including errors, use `Cache-Control:
no-store`. GET does not require an antiforgery token.

## Baseline, catch-up and polling

Start without `cursor`. `limit` defaults to 100 and accepts integers from 1 to 500. Continue with the opaque `nextCursor`; it is bound to the account and
instance stream and must not be decoded, edited, logged or shared.

Every successful response has `phase` (`Baseline` or `Changes`), bounded
`items`, `nextCursor`, `hasMore` and nullable `offlineAccessExpiresAt`.
An `Upserted` item contains `libraryId`, decimal-string `version`, `state` and
`library`, using the existing library list fields. A `Removed` item contains
only `libraryId`, `version` and `state`: it carries no name, description or
former role. Version zero represents an existing membership predating the
journal. Versions can exceed JavaScript's safe integer range; preserve them
as strings or use an exact integer representation.

Baseline pages use a library-ID keyset at an anchored account watermark.
They are current authorized projections, not a historical database snapshot
held between HTTP requests. A later change may remove a row from a remaining
baseline page. **Every baseline, including an empty or final page, requires
change-phase catch-up.** `hasMore` remains true and no offline lease is issued
until a change response proves the account caught up.

Follow `nextCursor` while `hasMore` is true. Changes use a fixed version target
per cycle. Repeated changes compact the same account/library pair; a row that
moves past that target is delivered in a later cycle. Each request reads its
metadata and page from one short, read-only RepeatableRead snapshot. Only a
caught-up `Changes` response sets `hasMore: false`, grants an offline access
expiry and renews cursor lineage. Poll its `nextCursor` for subsequent changes.
Backlog pages do not renew either period.

A baseline cursor lasts fifteen minutes. Incremental lineage defaults to
thirty days, evaluated against the current instance policy. A malformed,
foreign, tampered, unknown or oversized cursor returns HTTP 400 with code
`legivum.sync.cursor_invalid`. An authenticated cursor whose age, purge floor,
stream incarnation or version bounds cannot prove continuity returns HTTP 410
with code `legivum.sync.cursor_stale`. Invalid page sizes return HTTP 400 with
`legivum.sync.limit_invalid`.

On 410, begin a new baseline and mandatory catch-up for the account's read
cache. Preserve pending local writes and their operation IDs; a full resync
must not discard or recreate the outbox. Cache data must remain scoped to its
instance and account, and offline access must honor the server-issued expiry.
The web/PWA client applies this feed to its account partition as described
below. Native SQLite snapshot application remains a separate feature.

## Web/PWA client

While signed in, the client pulls pages of at most 100 libraries, commits each
page and cursor together in IndexedDB, and yields after every twenty requests.
It continues a finite backlog automatically, then polls about once per minute.
Network retries have jitter, exponential backoff, a fifteen-second request
deadline, and an eight-failure automatic budget. Focus or reconnect can restart
that budget. A failed request never grants or extends offline access.

Each instance origin and account has a separate partition. Schema version 4
adds library membership/checkpoint tables and library indexes for visited book
cache removal. Existing reading-progress operations and intake drafts keep
their IDs and content during upgrade and cache resynchronization. Stored cursors
are opaque; cross-tab notifications carry no library content or cursor.

Offline library metadata becomes readable only after baseline and mandatory
catch-up have committed. Offline lists show at most 100 libraries without
pagination. Visited book pages also require current membership and an unexpired
server lease; this library feed does not download a book catalog. Removed
membership deletes the corresponding book cache. Expiry, clock rollback, or
removal closes mounted offline views without waiting for network recovery.

A stale or invalid stored cursor resets only server read caches and starts a
fresh baseline. Pending reading-progress writes and intake drafts survive with
their operation and idempotency IDs unchanged. Server authorization still
controls any later write; a preserved operation is not permission to send it.
Storage failures leave the transaction's previous cursor and data intact and
do not trigger partition deletion.

Reload after online authentication resumes the durable cursor. **A fully
offline cold launch cannot currently establish the web authentication scope.**
This feature does not cache credentials or add offline authentication. Device
clock checks fail closed on observed rollback; they cannot prevent an actor
who controls the device and its stored data from retaining previously seen
content.

## Storage

Library membership changes use the compact, transactional
[membership journal](membership-journal.md). The account's durable
`purged_through_version` records the highest removed version that maintenance
has deleted. Extending retention does not recover those deleted signals.
Upserted signals and source memberships are never removed by this maintenance.

## Configure a self-hosted instance

The supplied Compose topology forwards these optional `.env` values:

| Variable                              | Default | Meaning                                                   |
| ------------------------------------- | ------- | --------------------------------------------------------- |
| `LEGIVUM_SYNC_ACCESS_LEASE_DAYS`      | `30`    | Offline access lease duration                             |
| `LEGIVUM_SYNC_CURSOR_LIFETIME_DAYS`   | `30`    | Maximum incremental cursor lineage age                    |
| `LEGIVUM_SYNC_REMOVED_RETENTION_DAYS` | `35`    | Minimum age before a removal becomes eligible for cleanup |

All values are positive integer days. Removal retention must cover cursor
lifetime; no fixed five-day margin or maximum of thirty days is imposed.
Values must fit the platform's UTC date range. Invalid settings stop startup
with a configuration error. Direct host configuration uses the corresponding
`LibrarySync:AccessLeaseDays`, `LibrarySync:CursorLifetimeDays` and
`LibrarySync:RemovedRetentionDays` keys.

Keep these settings consistent across every application replica. They are
fixed for the process lifetime: recreate the application containers after
changing Compose environment values. A shorter policy can invalidate existing
cursors. A longer policy cannot make a cursor older than the durable purge
floor safe again.

Maintenance runs every five minutes, scans at most 500 account states per tick
and deletes at most 500 expired removals from one available account. Account
keyset traversal gives other accounts progress while an account remains busy
or has a large backlog. Cleanup may run later than the configured minimum age.
The removal delete and purge-floor advancement commit atomically.

## Restore and stream identity

The database stores a singleton stream incarnation independently of account
version counters. The supported [restore-check workflow](self-hosting.md)
rotates it after restoring the dump, before the restored application starts.
Memberships, journal entries, counters and purge floors are preserved. Older
backups without the stream table receive a new incarnation when migrated.

For a custom database clone, point-in-time recovery or restore procedure,
stop application traffic and rotate the incarnation in the restored database
before starting the application:

```sql
UPDATE libraries.library_sync_stream
SET incarnation = pg_catalog.gen_random_uuid()
WHERE singleton;
```

Require exactly one updated row. Do not reset account counters or purge floors.
Retain the Data Protection key ring independently; rotating the stream does
not require rotating keys or logging out browser sessions. An ordinary
application restart must preserve both the database incarnation and key ring.
Migration downgrade and reapplication generate a new incarnation too.

The existing reading-progress push and its operation receipts are unchanged.
