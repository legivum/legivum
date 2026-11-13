# Library sync storage and retention

Library membership changes use the compact, transactional
[membership journal](membership-journal.md). The account's durable
`purged_through_version` records the highest removed version that maintenance
has deleted. Extending retention does not recover those deleted signals.
Upserted signals and source memberships are never removed by this maintenance.

## Configure a self-hosted instance

The supplied Compose topology forwards these optional `.env` values:

| Variable | Default | Meaning |
| --- | --- | --- |
| `LEGIVUM_SYNC_ACCESS_LEASE_DAYS` | `30` | Offline access lease duration |
| `LEGIVUM_SYNC_CURSOR_LIFETIME_DAYS` | `30` | Maximum incremental cursor lineage age |
| `LEGIVUM_SYNC_REMOVED_RETENTION_DAYS` | `35` | Minimum age before a removal becomes eligible for cleanup |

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

The pull endpoint and client application of snapshots are separate from this
storage prerequisite. Client pending writes must survive any later full resync.
