# Private book covers

A cover belongs to a book **in one library**. A library can select a local or
shared catalog edition and give that binding its own cover; another library's
binding remains independent. Members can view it. Owners, admins, and editors
can add, replace, or remove it. The original upload is discarded after the
server creates a bounded JPEG. Covers are never exposed through static files,
shared catalog search, or a public image URL.

The web and Android clients use the current authenticated API client to fetch
the JPEG. What was shown stays in memory while the app is open, and its object
URLs are revoked on logout and on account or instance change. A copy stays in
the offline database of the account, under the same rules as the saved book
lists: see [offline.md](offline.md#cover-pictures). Private images are never in
the PWA's HTTP cache.

## API

All routes use `/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}`.
Authentication is the existing first-party session cookie or Android bearer
token. Cookie mutations require the existing CSRF token.

| Method and suffix                  | Behavior                                                                                               |
| ---------------------------------- | ------------------------------------------------------------------------------------------------------ |
| `GET /cover`                       | Return `{ revision, present, canEdit, width, height }`; a binding without a cover has revision `0`.    |
| `GET /cover/content`               | Return the current `image/jpeg` bytes to an authorized member.                                         |
| `PUT /cover?expectedRevision=N`    | Send raw `image/jpeg` or `image/png` bytes, with an `Idempotency-Key` UUID. Replace only revision `N`. |
| `DELETE /cover?expectedRevision=N` | Remove the cover with an `Idempotency-Key` UUID and advance its revision.                              |

Successful mutations return the resulting revision and presence. A stale
revision or a reused operation key with different input returns `409`; retry a
network-ambiguous request with the **same** key and bytes. An operation key is
remembered for 30 days. Nonmembers and bindings outside the library receive
`404`; members without an editing role receive `403`. The API returns `413` for
oversized input, `415`/`422` for unsupported or invalid images, `429` when the
two decoder slots are occupied, and `503` when storage or the backup barrier is
unavailable. Responses use `no-store` and do not include filesystem object keys
or original filenames.

JPEG and PNG uploads are limited to 8 MiB, 8192 pixels per dimension and 16
million decoded pixels. The output JPEG is at most 1600 pixels on its longest
edge and 1 MiB. The server normalizes orientation, paints transparency on white,
and discards input metadata.

## Decoder resource check

`./scripts/legivum test-performance-smoke` includes a bounded cover benchmark.
It generates original deterministic fixtures outside each measured worker, then
runs two separately buffered inputs concurrently for three rounds. Each fixture
uses a fresh process after a small native-library warmup. The report records
runner CPU/runtime/filesystem, source revision, input/output sizes, nearest-rank
duration percentiles and process peak RSS relative to the pre-input baseline in
`artifacts/performance/M3-COVER-001/<run>/decoder-benchmark.json`.

Fixtures include 16-million-pixel PNG noise, a 16-million-pixel RGB-noise JPEG
with valid metadata padding to exactly 8 MiB, an over-limit pixel image and a
truncated maximum-byte JPEG. A run fails above 256 MiB incremental peak RSS for
two decoders or 5 seconds per encode. Bitmap pixels become immutable after
decode/drawing so Skia can share them without another full raster copy.
This measures the decoder process; HTTP/database/storage latency and total Host
memory require separate measurements. It does not claim a hard interruption
deadline for synchronous native code.

The same command serially runs two disposable PostgreSQL API probes with 1000
books: a no-cover list probe, then metadata/binary reads with 1000 covers created
through the authenticated API. They record 20 warmups and 200 samples per round,
the one authorization/binding projection plus one indexed Media projection,
and bounded filesystem inventory/copy timing. These use the in-process HTTP
pipeline and exclude TCP latency. The no-cover probe is portable to the
pre-feature baseline; compare its median of three p95 rounds on the same runner
against the current revision, with at most 20% regression. Reports live beside
the decoder report. Fixture data and identifiers are never included.

## Self-host storage and recovery

The Linux Host writes generated JPEGs to
`/var/lib/legivum/media/covers` on the persistent `media-data` Compose volume.
The directory must already exist, be owned by runtime UID 1654, and be writable
by that user. `Media:RootPath` selects another absolute Linux directory when
the operator supplies equivalent durable storage. `Media:MaximumStoredBytes`
optionally caps physical files, including retired and orphaned files; `0`
disables this local byte cap. The Host fails closed if the directory is missing
or unsafe. A background worker retries committed deletions and reconciles old
orphan files under the same backup barrier.

`docker compose run --rm backup` produces a v2 artifact with the PostgreSQL
dump and the exact set of current cover files. The backup holds an advisory
barrier while it dumps and copies. `restore-check` verifies inventory, hashes,
database rows, and copied bytes using disposable PostgreSQL and media storage.
Keep the complete artifact together. The ASP.NET Data Protection key volume is
separate and needs its own backup; see [self-hosting](self-hosting.md).

Reads share a nonblocking advisory lease, allowing multiple book cards to load
concurrently. Mutations, cleanup and backup acquire an exclusive lease. Backup
database commands, dump, copy, checksum and validation share one remaining
600-second budget, with a five-second forced termination grace for a blocked
command. `LEGIVUM_BACKUP_TIMEOUT_SECONDS` may shorten that budget to a canonical
integer from 1 through 600; the Compose default remains 600 seconds. A timed-out
backup releases its lock and does not publish an artifact.
