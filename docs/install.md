# Install Legivum

Legivum runs on a computer of your own: a home server, a NAS, a rented server
or the computer you are reading this on. You need Linux and
[Docker](https://docs.docker.com/engine/install/) with its Compose plugin.
macOS with Docker Desktop should work too, but has not been tried.

## Install

```bash
curl -fsSL https://github.com/legivum/legivum/releases/latest/download/install.sh | sh
```

This makes a folder named `legivum`, asks how you want to open Legivum, starts
it, and prints a link. Open the link within 15 minutes to create your account.

If you would rather look before you run it, download `install.sh` from the
[releases page](https://github.com/legivum/legivum/releases) and read it first.

All commands below are run inside the `legivum` folder.

A home server with an app store, such as CasaOS, can also run Legivum from
[one Compose file](home-server.md), without a terminal.

## Choose how you open it

You can change this later; run the command again with another choice.

| You want to open it | Command |
| --- | --- |
| on this computer only | `./legivum setup --local` |
| from phones and computers at home | `./legivum setup --lan` |
| from anywhere, at your own domain | `./legivum setup --domain books.example.org` |
| from anywhere, through HTTPS you already have | `./legivum setup --origin https://books.example.org` |

**At home** the connection is not encrypted: others on the same network could
read your password. Use it only on a network you trust. In the Android app,
turn on **Allow insecure HTTP on a private network**.

**At your own domain** the certificate is fetched and renewed for you. The
domain must point to this computer, and ports 80 and 443 must reach it.

**With [Tailscale](https://tailscale.com)** you need neither a domain nor open
ports, and it works away from home too. On the computer that runs Legivum:

```bash
tailscale serve --bg 8080
./legivum setup --origin https://your-computer.your-network.ts.net
```

The first command prints the address to use in the second one. Install
Tailscale on your phone as well.

## Update

```bash
./legivum update
```

This saves a backup, moves to the newest version and waits until it runs. If
the new version does not start, the old one comes back with your books as they
were.

## Back up and restore

```bash
./legivum backup
./legivum backups
./legivum restore legivum-backup-20260826T120000Z-0123456789ab
```

A backup holds the books, accounts, reading history and photos. It goes to the
`backups` folder. Copy it to another device: a backup on the same disk is lost
with that disk. It is not encrypted, so keep it somewhere private.

Restoring replaces everything that is there now. The present state is saved
first, and stays if the backup cannot be put in place.

To move to another computer, install Legivum there, copy the backup into its
`backups` folder and restore it.
A backup holds no sign-in secrets, so sign in again on your phones there, and
connect your assistants once more.

## When something is wrong

| | |
| --- | --- |
| See what is running | `./legivum status` |
| Read the messages | `./legivum logs` |
| The first link is too old | `./legivum setup-link` |
| Forgotten user name | `./legivum accounts` |
| Forgotten password | `./legivum reset-link NAME` |

## Settings

The file `.env` holds the settings, such as the port. To get better details for
Turkish or older books, connect a library's catalogue there; see
[where book details come from](book-sources.md). Run `./legivum start`
afterwards.

Keep the whole folder. Without `secrets/` the database cannot be opened.

## Remove it

`docker compose -p legivum down` stops Legivum and keeps your books. Adding
`--volumes` deletes them for good.

Running the containers by hand, using your own PostgreSQL, and how all of this
is protected is described in the [self-hosting reference](self-hosting.md).
