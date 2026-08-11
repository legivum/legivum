# Self-hosting

This guide describes source-based local evaluation of the current Legivum
foundation. It is not an installable release or a supported production upgrade
path. First-administrator setup, local username/password authentication, and a
secure web session now exist and are described below. Backup and restore and a
first-class TLS deployment profile still do not exist yet.

The supplied Compose topology publishes Legivum only at `127.0.0.1`. It does
not support LAN or public Internet exposure. Do not change that bind to
`0.0.0.0`. Private-network access requires an operator-managed, correctly
configured TLS reverse proxy and additional security review; that is not a
first-class M0 deployment profile.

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
runtime stages. Multi-architecture publishing is deferred to the release and CI
work; this repository does not currently publish a registry manifest.

## Configure the deployment

Copy the non-secret example configuration:

```bash
cp .env.example .env
```

The example selects the local image, loopback port `8080`, the canonical origin
`LEGIVUM_ORIGIN` used to build the setup link, and two secret-file paths. It
contains no credential. `LEGIVUM_ORIGIN` must be an absolute root URL; loopback
HTTP and any HTTPS origin are accepted, and it should match how the browser
reaches the application. Keep real secrets out of `.env`, command-line
arguments, shell history, and source control.

The same canonical origin is supplied to both the long-running application and
the one-shot admin service. When it is HTTPS, Legivum marks the session and
antiforgery cookies `Secure` even though the container itself receives HTTP
behind a TLS-terminating reverse proxy. The application does not trust incoming
`Forwarded` or `X-Forwarded-*` headers to make this decision. An invalid,
non-loopback HTTP, credential-bearing, or non-root origin stops startup; the
loopback HTTP default remains available for the documented local-only setup.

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

Running `docker compose down --volumes` permanently deletes the database volume
and all Legivum data in it. Use that destructive command only when intentionally
discarding this local evaluation instance. A backup/restore workflow is not yet
provided, so do not treat this M0 topology as the only copy of valuable data.

## PostgreSQL storage

The `database-data` named volume is mounted at `/var/lib/postgresql`. PostgreSQL
18 stores its cluster in a version-specific subdirectory below that path; do
not change the mount to `/var/lib/postgresql/data` and do not edit volume files
by hand. Ordinary `docker compose down`, container replacement, and app
restarts retain the named volume.

## Data Protection key ring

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
automatically. An already-established session cookie and its database record are
not cryptographically invalidated by key loss: the next call to
`GET /api/v1/auth/me` mints fresh antiforgery material for that browser, so a
still-valid session keeps working and no user account data is lost. Ordinary
`docker compose down`, container replacement, and app restarts retain the
volume. Back up the `data-protection-keys` volume together with the database
volume, and do not run `docker compose down --volumes` unless you intend to
discard both. A future release process will define the full backup and restore
workflow.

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
the migration succeeds. It does not provision, configure, back up, or add TLS
to the external server. Database reachability and migration compatibility are
reflected by application readiness. Stop or remove this topology by adding
`--file compose.external-db.yaml` to the corresponding Compose commands above.

## Updates and compatibility

There is no released predecessor or supported upgrade path at M0. To evaluate
a newer source revision, review its repository changes and migration notes,
build a new explicit image tag, and run the repository verification gates
before changing `LEGIVUM_IMAGE`. Never use `latest` as an implicit production
update policy. A future release process will define backup, restore-check,
version compatibility, image provenance, and rollback procedures.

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
