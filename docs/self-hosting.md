# Self-hosting reference

To simply install and use Legivum, follow [Install Legivum](install.md). This
page is for running the containers by hand, from source.

This guide describes source-based local evaluation of Legivum: building the
image from this repository and running its containers yourself. It is not a
supported production upgrade path. Updates, restoring a backup in place and
HTTPS for your own domain belong to the [installation](install.md).

The supplied Compose topology publishes Legivum only at `127.0.0.1` by
default. HTTPS through an operator-managed reverse proxy remains the
recommended network deployment. An explicit insecure-HTTP override is also
available for a trusted private network; it is disabled by default, accepts
only a literal RFC 1918 IPv4 address, and never exposes PostgreSQL. HTTP sends
passwords, tokens, and library traffic without encryption. Never use this
override on public, shared, hotel, or café networks and never bind it to
`0.0.0.0`.

To opt in, set both values to the computer's private IPv4 address and start
Compose with the override:

```bash
export LEGIVUM_INSECURE_HTTP_BIND=192.168.1.20
export LEGIVUM_ORIGIN=http://192.168.1.20:8080
docker compose -f compose.yaml -f compose.insecure-http.yaml up --detach --wait
```

The Android app separately defaults to HTTPS. On its instance screen, enter
the same URL and enable **Allow insecure HTTP on a private network**. This
double opt-in prevents either an operator typo or a client typo from silently
downgrading transport security.

## Requirements

- a Linux Docker Engine that can build Linux containers;
- Docker Compose v2 (`docker compose`);
- Git and a local checkout of this repository;
- OpenSSL for the secret-generation example;
- enough free storage for the build cache, application image, and PostgreSQL
  data.

The running topology needs only Docker, the application image, and PostgreSQL.
Node.js and the .NET SDK are build stages and are not present in the final
runtime image.

## Build the image

From the repository root, build and name the local image used by the example
configuration:

```bash
docker build --target runtime --tag legivum:0.0.0-local .
```

The Dockerfile uses digest-pinned official base images. Local builds currently
support `linux/amd64` and `linux/arm64`, the shared platform set of all build and
runtime stages. The images of a release are published for both processor types
at `ghcr.io/legivum/legivum`; [Release Legivum](releasing.md) describes how.

## Configure the deployment

Copy the non-secret example configuration:

```bash
cp .env.example .env
```

The example selects the local image, loopback port `8080`, the canonical origin
`LEGIVUM_ORIGIN` used to build the setup link, two secret-file paths, and the
non-secret backup directory/host UID/GID. It contains no credential. Change
`LEGIVUM_RECOVERY_UID` and `LEGIVUM_RECOVERY_GID` when `id -u` or `id -g` is not
`1000`; the non-root recovery process uses these IDs to write host-owned
artifacts. `LEGIVUM_ORIGIN` must be an absolute root URL; loopback HTTP and
HTTPS origins are accepted by default. Private-LAN HTTP requires the explicit
override described above, and the origin must match how the browser reaches
the application. Keep real secrets out of `.env`, command-line
arguments, shell history, and source control.

The same canonical origin is supplied to both the long-running application and
the one-shot admin service. When it is HTTPS, Legivum marks the session and
antiforgery cookies `Secure` even though the container itself receives HTTP
behind a TLS-terminating reverse proxy. The application does not trust incoming
`Forwarded` or `X-Forwarded-*` headers to make this decision. An invalid,
unapproved non-loopback HTTP, credential-bearing, or non-root origin stops
startup; the loopback HTTP default remains available for local-only setup.

Create the secret directory and two single-line UTF-8 files. The password below
is generated as hexadecimal so it can be placed safely in an Npgsql connection
string without quoting:

```bash
mkdir -p secrets
chmod 0700 secrets
openssl rand -hex 32 > secrets/postgres-password
database_password="$(tr -d '\r\n' < secrets/postgres-password)"
printf 'Host=database;Port=5432;Database=legivum;Username=legivum;Password=%s' \
  "$database_password" > secrets/database-connection
unset database_password
chmod 0644 secrets/postgres-password secrets/database-connection
```

This is the whole model, and it works without `sudo`: the `secrets` directory
is owner-only (`0700`), so no other host user can read or traverse into it,
while each secret file is mode `0644`. Compose mounts each secret file into the
application, migrator, and admin containers, where the non-root runtime user
(UID 1654) is neither the host owner nor in its group; a read-permitted file is
what lets that user read it. Do not restrict the files to owner-only read (for
example `chmod 0600`, or an equivalent restrictive `umask`): that leaves them
unreadable by UID 1654 inside the container and Compose fails to start. Never
make the files group- or world-writable. The owner-only directory is what keeps
the readable files private on the host.

The connection-string adapter accepts at most 16 KiB of strict UTF-8, rejects
NUL and embedded line breaks, and removes only one terminal newline. The
generated connection string deliberately has no terminal newline. The
PostgreSQL password file may have the newline produced by `openssl`.

## Start and inspect

Start the database, run the one-shot migrator, and wait for the application
health check:

```bash
docker compose up --detach --wait
```

Inspect all services, including the completed migrator:

```bash
docker compose ps --all
```

Follow logs when diagnosing startup. Logs are operational output and must
still be stored and shared as sensitive deployment data:

```bash
docker compose logs --follow app migrate database
```

The loopback application URL is `http://127.0.0.1:8080/` unless
`LEGIVUM_APP_PORT` was changed. Check the dependency-free liveness endpoint and
the database-and-migration readiness endpoint:

```bash
curl --fail http://127.0.0.1:8080/health/live
curl --fail http://127.0.0.1:8080/health/ready
```

Both return `{"status":"healthy"}` with HTTP `200` when the stack is ready.
Readiness returns a detail-free HTTP `503` if PostgreSQL is unreachable or the
migration set does not match. See the complete [health and observability
contract](observability.md).

## Create the first administrator

A fresh instance has no accounts. Create the first administrator with the opt-in
admin service. It is gated behind the `admin` Compose profile, so it never
starts with `docker compose up`; you invoke it explicitly for a single command
and it exits. Run:

```bash
docker compose run --rm admin setup-link
```

This prints a single-use setup link that embeds the origin from `LEGIVUM_ORIGIN`
and a 15-minute credential carried only in the URL fragment. Open the link in a
browser, choose the administrator username and password, and finish setup. The
credential is one-time: issuing a new link revokes the previous one, and once
the administrator exists no further link can be created. Treat the printed link
as a secret and do not store it. On the external-PostgreSQL topology the same
command works with `--file compose.external-db.yaml` added.

The admin service uses the same immutable image and the same hardening
(non-root UID 1654, read-only root filesystem, dropped capabilities,
no-new-privileges, bounded tmpfs) as the application, and it publishes no port.

## Reset a forgotten password

The same admin service recovers access to any account. Find the username if it
was forgotten:

```bash
docker compose run --rm admin list-accounts
```

This prints one line per account with its username, whether it is an
administrator, whether it is active, and its creation date. Then create a reset
link for that account:

```bash
docker compose run --rm admin reset-link <username>
```

The link opens `/reset-password` with a 15-minute, single-use credential in the
URL fragment, exactly like the setup link. Issuing another link for the same
account revokes the previous one. Choosing a new password ends every browser
and device session of the account, including the Android app, so the reader
signs in again everywhere with the new password. The database stores only a
hash of the credential, and the security audit log records that a link was
issued and used without recording the link itself. Treat the printed link as a
secret and hand it only to the account's owner.

## Restart and stop

Restart only the application without rerunning migrations:

```bash
docker compose restart app
docker compose ps --all
```

Stop containers while retaining them and the database volume:

```bash
docker compose stop
```

Remove the containers and network while retaining the named volume:

```bash
docker compose down
```

Running `docker compose down --volumes` permanently deletes the database and
private cover volumes and all Legivum data in them. Use that destructive command only when intentionally
discarding this local evaluation instance, and only after checking an off-host
backup where the data matters.

## Back up and restore-check the database and private covers

Create the ignored, owner-only artifact directory once:

```bash
mkdir -p backups
chmod 0700 backups
```

Create a logical backup while the bundled database is running:

```bash
docker compose run --rm backup
```

The final line reports an artifact name such as
`legivum-backup-20260826T120000Z-0123456789ab`. Each artifact is an owner-only
directory containing exactly `database.dump`, `manifest.txt`, `SHA256SUMS`,
`objects.txt`, and `objects/`. The dump uses PostgreSQL custom format. The
inventory and checksums cover every currently referenced private cover file.
The backup holds a short-lived application write barrier across the database
snapshot and file copy. A partial or structurally
invalid dump is removed instead of being reported as successful.

Treat the complete artifact as sensitive user data. Copy it to encrypted,
access-controlled off-host storage and apply your own retention policy. The
checksums detect corruption; they are not encryption or proof against a
malicious party that can replace both the dump and its checksums.

Before relying on an artifact, restore it into Legivum's disposable,
network-internal PostgreSQL service. Use only the artifact name printed by the
backup command:

```bash
export LEGIVUM_RESTORE_ARTIFACT=/backups/legivum-backup-20260826T120000Z-0123456789ab
docker compose rm --force --stop restore-database
docker compose run --rm restore-check
docker compose rm --force --stop restore-database
unset LEGIVUM_RESTORE_ARTIFACT
```

The restore-check service validates the exact file list, strict manifest,
checksums, and archive listing before it connects. It can connect only to the
fresh `restore-database` service, which has no published port and stores its
entire cluster in bounded tmpfs. It rejects a non-empty target, restores with
`--no-owner --no-privileges --exit-on-error`, then verifies migration history,
validated constraints, and valid indexes. It never overwrites the running
`database` service. Private cover bytes are checked against restored database
rows and copied only to an isolated temporary directory. A successful check proves that this artifact restored now;
schedule and monitor repeated checks according to the value of your data.

Historical v1 database-only artifacts remain readable if they contain no cover
objects. The v2 artifact includes private covers but does not contain the
`data-protection-keys` volume; back up that volume separately.
Losing the key ring has the browser/session consequences described below even
when the PostgreSQL restore succeeds.

## PostgreSQL storage

The `database-data` named volume is mounted at `/var/lib/postgresql`. PostgreSQL
18 stores its cluster in a version-specific subdirectory below that path; do
not change the mount to `/var/lib/postgresql/data` and do not edit volume files
by hand. Ordinary `docker compose down`, container replacement, and app
restarts retain the named volume.

## Data Protection key ring

Library sync retention defaults to a thirty-day cursor lifetime and at least
thirty-five days of removal retention. Self-hosted instances can configure
these periods; see [library sync storage and retention](library-sync.md).
The restore-check workflow also retires the restored library stream identity
before application traffic resumes, preserving account counters and purge floors.

`GET /api/v1/auth/me` accepts either a browser session cookie or a native
Bearer access token. Browser requests receive antiforgery material as before.
Bearer requests return the current account with an empty `csrfToken` and do
not issue browser cookies. An invalid or revoked Bearer credential returns
`401` even when the request also carries a valid browser cookie.

The application persists its ASP.NET Core Data Protection key ring on the
`data-protection-keys` named volume, mounted only into the `app` service at
`/var/lib/legivum/data-protection-keys`. The image pre-creates that directory
owned by UID 1654, so the volume is writable by the non-root app even though the
container root filesystem is read-only. A stable application name keeps the keys
valid across restarts and image upgrades.

This key ring protects the antiforgery token and other Data-Protection
payloads. It does not protect the authenticated web session: the session cookie
carries an opaque, server-issued token whose hash is stored in the database, so
a session stays valid for as long as its database record does, independent of
the key ring.

If the `data-protection-keys` volume is lost or deleted, every previously issued
antiforgery cookie and token is invalidated and any payload protected with the
old keys can no longer be read; the application generates a fresh key ring
automatically. The same happens when a database is restored beside another key
ring. Legivum then replaces its sealed sign-in keys: Android devices sign in
again, and access keys and connected assistants are ended. If you have a copy of
the old key ring, put it into the volume before the first start, or this has
already happened. For the same reason, two installations with key rings of their
own must never share one database. An already-established session cookie and its database record are
not cryptographically invalidated by key loss: the next call to
`GET /api/v1/auth/me` mints fresh antiforgery material for that browser, so a
still-valid session keeps working and no user account data is lost. Ordinary
`docker compose down`, container replacement, and app restarts retain the
volume. Back up the `data-protection-keys` volume separately alongside the
database artifact, and do not run `docker compose down --volumes` unless you
intend to discard both. The logical database command above does not copy this
volume.

## External PostgreSQL

The tested external-database topology uses the same hardened application image
without starting the bundled PostgreSQL service. First replace the contents of
`secrets/database-connection` with a connection string for an already reachable
PostgreSQL server. Keep the file single-line and readable by UID 1654. Then run:

```bash
docker compose --file compose.external-db.yaml up --detach --wait
docker compose --file compose.external-db.yaml ps --all
docker compose --file compose.external-db.yaml logs --follow app migrate
```

This topology needs `LEGIVUM_IMAGE`, `LEGIVUM_APP_PORT`, and
`ConnectionStrings__Database_FILE`; it ignores `LEGIVUM_DB_PASSWORD_FILE`. It
runs the one-shot migrator and starts the loopback-only application only after
the migration succeeds. It does not provision, configure, or add TLS to the
external server. Database reachability and migration compatibility are
reflected by application readiness. Stop or remove this topology by adding
`--file compose.external-db.yaml` to the corresponding Compose commands above.

To back up an external database, place its database-user password in a
single-line file inside the owner-only `secrets` directory, make that file mode
`0644` for the non-root recovery container, and provide the explicit libpq
coordinates only for the recovery command:

```bash
export LEGIVUM_RECOVERY_DB_PASSWORD_FILE=./secrets/recovery-database-password
export LEGIVUM_RECOVERY_PGHOST=postgres.example.internal
export LEGIVUM_RECOVERY_PGDATABASE=legivum
export LEGIVUM_RECOVERY_PGUSER=legivum
docker compose --file compose.external-db.yaml run --rm backup
unset LEGIVUM_RECOVERY_DB_PASSWORD_FILE LEGIVUM_RECOVERY_PGHOST \
  LEGIVUM_RECOVERY_PGDATABASE LEGIVUM_RECOVERY_PGUSER
```

Add `--file compose.external-db.yaml` to the bundled restore-check commands to
check that artifact. The restore target remains the same isolated ephemeral
service; these source coordinates are never used as a restore destination.

## Updates and compatibility

An installation updates with `./legivum update`; see
[Install Legivum](install.md#update). A source build has no supported upgrade
path. To evaluate a newer source revision, review its repository changes and
migration notes, build a new explicit image tag, and run the repository
verification gates before changing `LEGIVUM_IMAGE`. Never use `latest` as an implicit production
update policy. The backup manifest records compatibility evidence but does not
create a supported downgrade or rollback promise.

## Dependency and license inventory

The runtime topology uses a digest-pinned Microsoft ASP.NET runtime base and a
version-specific PostgreSQL `18.4-alpine` service image. Node.js and the .NET
SDK are build-only bases. Application package versions are locked by
`pnpm-lock.yaml` and the central .NET package files. Project licensing and
current third-party attributions are recorded in [LICENSE](../LICENSE) and
[NOTICE](../NOTICE). Security reports belong through the private process in
[SECURITY.md](../SECURITY.md).

The canonical security gate scans the repository for secrets and deployment
misconfiguration and scans the built image for fixed high and critical
vulnerabilities. The public verification manifest also requires dependency,
architecture, contract, migration, deployment, and production-build gates; no
required command is permitted to skip.
