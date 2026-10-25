# Private book covers

A cover belongs to a book **in one library**. A library can select a local or
shared catalog edition and give that binding its own cover; another library's
binding remains independent. Members can view it. Owners, admins, and editors
can add, replace, or remove it. The original upload is discarded after the
server creates a bounded JPEG. Covers are never exposed through static files,
shared catalog search, or a public image URL.

The web and Android clients use the current authenticated API client to fetch
the JPEG as a Blob. They revoke its object URL on refresh, logout, account or
instance change, and component removal. The offline book list shows its normal
placeholder; private image bytes are not stored in the PWA cache or offline
database.

## API

All routes use `/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}`.
Authentication is the existing first-party session cookie or Android bearer
token. Cookie mutations require the existing CSRF token.

| Method and suffix | Behavior |
| --- | --- |
| `GET /cover` | Return `{ revision, present, canEdit, width, height }`; a binding without a cover has revision `0`. |
| `GET /cover/content` | Return the current `image/jpeg` bytes to an authorized member. |
| `PUT /cover?expectedRevision=N` | Send raw `image/jpeg` or `image/png` bytes, with an `Idempotency-Key` UUID. Replace only revision `N`. |
| `DELETE /cover?expectedRevision=N` | Remove the cover with an `Idempotency-Key` UUID and advance its revision. |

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
