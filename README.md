# Legivum

Legivum keeps track of the books you own and what you read. It runs on a
computer of your own, so your library stays with you, and the people you live
with can share it. You open it in a browser or in the Android app.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/shelf-dark.webp">
  <img src="docs/images/shelf-light.webp" alt="A library shown as two shelves of book spines, sorted by title" width="800">
</picture>

It is meant for people with shelves at home who want to know what is on them:
which edition, in which room, read or not. You need a Linux computer that can
run Docker, such as a home server or a NAS.

## What it does

- **Add a book by photographing its cover.** Legivum reads the title, looks the
  book up and suggests its details. You can also scan the barcode, type the
  ISBN, or type everything yourself.
- **See your books as covers or on a shelf.** Your own photos of covers and
  spines are used where you took them. Other books get a drawn cover whose
  layout and colour you can choose.
- **Know which copy you have.** Each copy has a place, a binding, a condition
  and a private note. Printed books, e-books and audiobooks fit side by side.
  Categories of your own and the series of a book keep them in order.
- **Follow your reading.** Record your progress, time a session, and keep the
  history of books you finished, set aside or read again. Set a goal for the
  year, and keep quotes and thoughts. Your reading belongs to your account, also
  in a shared library.
- **Share a library.** Invite people with a link and choose whether they may
  look, edit or manage.
- **Search all your libraries** by title, contributor or ISBN, and filter by
  room or by what you have not read yet.
- **Look without a connection.** The Android app, and a browser over HTTPS or on
  the same computer, keep the list of your books and search it. See
  [what works offline](docs/offline.md).
- **Take your data with you** as tables for a spreadsheet.

The interface is in English and Turkish, light and dark.

<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/phone-covers-dark.webp">
    <img src="docs/images/phone-covers-light.webp" alt="The same library as covers on a phone" width="240">
  </picture>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/phone-photo-dark.webp">
    <img src="docs/images/phone-photo-light.webp" alt="A photographed cover with its four corners marked, ready to be straightened" width="240">
  </picture>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/phone-reading-dark.webp">
    <img src="docs/images/phone-reading-light.webp" alt="Books being read, with the current page of each, and the reading history" width="240">
  </picture>
</p>

## A young project

Legivum had its first release in December 2026. One person maintains it in their
spare time, so expect rough edges and keep [backups](docs/install.md#back-up-and-restore).
You cannot import a book list yet, and the programming interface may
change between versions. The [roadmap](ROADMAP.md) says what may come next, and
the [changelog](CHANGELOG.md) what each version brought.

## Install

On a Linux computer with [Docker](https://docs.docker.com/engine/install/):

```bash
curl -fsSL https://github.com/legivum/legivum/releases/latest/download/install.sh | sh
```

It asks how you want to open Legivum, starts it and prints a link for creating
your account. [Install Legivum](docs/install.md) explains the choices, updates,
backups and removal. To run the containers by hand or build them from source,
see the [self-hosting guide](docs/self-hosting.md).

## The Android app

Download the `.apk` file from the
[releases page](https://github.com/legivum/legivum/releases) and open it on a
phone with Android 7 or newer. On first start, enter the address of your
Legivum. The app needs a connection to start; it is not in an app store.

On other phones, use the browser.

## Where book details come from

Legivum asks [Open Library](https://openlibrary.org), the union catalogue of
Turkish libraries for Turkish books, and a library catalogue of your choice if
you add one. They receive the ISBN or the words you search for, never your
account or your photos. More in
[where book details come from](docs/book-sources.md).

## Ask an assistant about your books

You can let Claude or another AI assistant read your library, so it can suggest
the next book from your own shelf. You choose what it sees. If you allow it, it
can also keep your list of books to read; it can change nothing else. See
[connect an AI assistant](docs/assistants.md).

## Take part

[Report a bug or suggest an idea](https://github.com/legivum/legivum/issues/new/choose).
To change the code or the documentation, start with
[CONTRIBUTING.md](CONTRIBUTING.md). Report security problems privately, as
described in [SECURITY.md](SECURITY.md).

## Licences

The server is licensed under `AGPL-3.0-only`. The web and Android apps, the API
description and the documentation are licensed under `Apache-2.0`.
[LICENSE](LICENSE) lists which part has which licence. The name and the logo are
covered by [TRADEMARKS.md](TRADEMARKS.md).
