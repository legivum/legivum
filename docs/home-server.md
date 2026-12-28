# Legivum on a home server with an app store

For home servers such as CasaOS that install an app from a single Compose file.
[`deploy/store/compose.yaml`](../deploy/store/compose.yaml) needs no terminal and no
second file. If you can use a terminal, [Install Legivum](install.md) gives you more:
encryption at your own domain, and commands for backups and for putting them back.

## Install

Give the file to your server as a custom app and set `LEGIVUM_VERSION`, for example
`0.3.0`. You may also set:

| Setting        | What it is                               | At first                |
| -------------- | ---------------------------------------- | ----------------------- |
| `LEGIVUM_PORT` | The port you open Legivum at             | `8095`                  |
| `LEGIVUM_DATA` | The folder with everything Legivum keeps | `/DATA/AppData/legivum` |

The first start takes a minute. It makes the folders and a random password for the
database.

## Create your account

Open Legivum, for example at `http://casaos.local:8095`. It asks for a setup code. The
code is in the file `SETUP-CODE.txt`, in the folder `setup` of the folder above. Open it
with the file manager of your server. It shows that the server is yours: without it,
whoever finds the page first could make themselves the administrator.

The code works once. After a day the file has a new one, and after your account exists
the file is gone.

## The connection is not encrypted

Any address of your home works: the name of the server or its IP address. Others on the
same network could read your password, so use it only on a network you trust, and do
not open the port to the internet. Legivum says so when you sign in and leaves the
choice to you.

- **Camera:** browsers open the live camera only over HTTPS. Choosing a photo works
  everywhere, and on a phone that lets you take one.
- **Android app:** enter the IP address, such as `http://192.168.1.20:8095`, and turn on
  **Allow insecure HTTP on a private network**. The app does not take names such as
  `casaos.local`.
- **Without a connection:** the app keeps your list of books. A browser does so only
  over HTTPS.

## Updates and backups

Before another version starts, Legivum saves the books and photos to the folder
`backups`. If that fails, the new version does not start and nothing is changed. The
newest three of these backups are kept.

Copy the whole folder to another device now and then: a backup on the same disk is lost
with that disk. The folder `system` holds the password of the database; without it the
folder `database` cannot be opened.

To put a backup back, install Legivum [with the terminal](install.md) of the same
version or a newer one, copy the backup into its folder `backups` and run
`./legivum restore NAME`. This is also the way to move to another computer.

## A forgotten password

Another administrator cannot see or change it, but the server can make a link. Open a
terminal in the container `app` and run, with the name of the account:

```bash
dotnet management/Legivum.Management.dll reset-link NAME
```

In the link it prints, replace `http://127.0.0.1:8080` with the address you use, and
open it within 15 minutes.
