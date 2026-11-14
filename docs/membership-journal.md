# Membership change capture

Libraries maintains a compact change signal for each account/library pair.
PostgreSQL records it in the same transaction as the source membership change;
ordinary tracked EF, bulk EF and raw SQL writes all use this boundary.

`account_library_sync_states` stores the account's last allocated version.
`library_change_journal` stores only the account/library identifiers, version,
`Upserted` or `Removed` state and a database timestamp. It contains no library
name, description or previous role. It is a current projection signal, not an
audit history: repeated changes replace the same pair's entry.

An `AFTER ROW` trigger allocates the next version with an indexed account
upsert and writes the compact entry. The account row lock serializes committed
changes for that account; a rollback also rolls back its version and entry.
Versions, rather than timestamps or PostgreSQL sequences, define this order.
Different accounts have independent counters. Arbitrary multi-account bulk
transactions can deadlock; PostgreSQL aborts the affected transaction atomically.

Unchanged updates and inserts discarded by `ON CONFLICT DO NOTHING` produce no
signal. Membership identity changes and `TRUNCATE`, including a cascading
truncate, are rejected. Normal cascading row deletion records `Removed` without
a foreign key that would delete the signal with its source library.

The additive migration preserves existing memberships without fabricating past
changes. A later snapshot can treat an existing membership with no journal entry
as version zero. Downgrading removes only the new derived storage and capture
function/triggers; membership rows survive. Once a pull protocol relies on this
journal, that protocol must define downgrade and full-resync compatibility first.

The trigger runs with the caller's privileges, a fixed `pg_catalog` search path
and schema-qualified relations. It does not authorize a user or grant database
privileges. This integrity boundary covers ordinary DML; schema-owner DDL,
disabled triggers, replication mode or deliberate corruption of derived tables
are outside its guarantee. The supported Compose topology currently shares a
database credential between application and migration processes; this feature
does not claim to introduce database-role separation.

The journal itself adds no pull endpoint or client state. The additive
[sync retention layer](library-sync.md) configures removal cleanup, records a
durable purge floor and retires stream identity after a supported restore.

The focused real PostgreSQL tests are:

```bash
dotnet test --project tests/Legivum.Persistence.IntegrationTests/Legivum.Persistence.IntegrationTests.csproj --configuration Release -- --filter-class Legivum.Persistence.IntegrationTests.LibraryMembershipJournalIntegrationTests
```

They exercise commit/rollback races by observing PostgreSQL blocking PIDs,
tracked/bulk/raw writes, no-op replay, savepoints, capture failure, overflow,
identity/truncate rejection, upgrade and downgrade. A 10,000-membership probe
measures prepared role updates before/after migration and explains an actual
production update, including its trigger call. It reports trigger timing and
verified unique conflict keys; it does not claim that `EXPLAIN` exposes the
nested PL/pgSQL statement plans. Reports are written below
`artifacts/performance/M2-JRN-001` and contain no fixture identifiers or content.
