# Legivum on a phone without a server

The Android app asks at its first start where the books should live. **On this phone**
needs no account and no server, and only looking up a book needs the internet. This page says how that works, for people
who change the code and for those who want to know what happens to their books.

![Six screens in Turkish: choosing the phone, adding a book, reading progress, the backup page, bringing a backup back, and what a server adds](images/phone-only.webp)

## Where the books are

In the app's own folder: a small database with one record for each thing (a library, a
book, the readings of a book) and one file for each picture. None of it is sent anywhere;
only a lookup, described below, leaves the phone.
Android removes the folder together with the app, so **a backup file is the only second
copy**. The home page reminds of it once twenty books have been added since the last one.

Books waiting in the review queue are not in a backup until they are added.

## How it works

The screens do not know whether there is a server. They send the same requests, and
`apps/web/src/local/localBackend.ts` answers them inside the app. The files beside it
hold one area each: books, places, covers, reading, notes, goals, the list of books to
read, search.

Every answer must be the one the server gives, with the same rules, refusals and orders.
`src/local/test/scenario.ts` proves it: its steps run against a real server and against
the phone, and the answers are compared. To add an operation:

1. Add its steps to the scenario, with the refusals and not only the good case.
2. Let a fresh, throwaway server write its answers down. Never write them by hand and
   never use a server somebody keeps books on:
   `node scripts/local/askServer.ts ADDRESS SESSION.json - SETUP_TOKEN` signs in, then
   `node scripts/local/askServer.ts ADDRESS SESSION.json src/local/test/serverAnswers.json`.
3. Write the phone's side until `src/local/localBackend.browser.test.ts` passes.

What only a server can do is not shown at all, instead of showing buttons that fail. Ask
`useHasServer()`. Whole pages are listed in `modules/phone/serverOnlyPaths.ts` and lead to
the one page that explains what a server adds. `src/app/phoneAlone.browser.test.tsx` opens
every page without a server and fails when one asks for something the phone cannot answer.

Ids are made on the phone and never change, so that a later move to a server can keep
them.

## Looking up a book

No server does not mean no internet: the phone asks
[Open Library](https://openlibrary.org) itself, for an ISBN that was typed or scanned, and
for words that were typed or read from a photo of the cover. Before the first lookup the
page **Add books** says what is sent and asks. Until somebody says yes nothing is sent,
and the switch on the same page stops it again. The answer is kept on this phone only and
is not part of a backup.

![Four screens in Turkish: the question before the first lookup, a book found from its cover, one found by its ISBN, and no connection](images/phone-lookup.webp)

Sent are the ISBN or the words, and that Legivum asks. Photos are read on the phone.
Each result links to its record at Open Library. Turkish books are often missing there.
When nothing is found or there is no connection, the app says so and goes on by hand with
what was read. [Where book details come from](book-sources.md#a-phone-without-a-server)
has the rules for asking.

The code is in `apps/web/src/local/internet`. It answers the server's two lookup requests
with the server's rules, as far as one source needs them: which questions are asked, how
answers are read, ranked and freed of repeats, misread letters, lost accents.
`src/local/test/openLibraryCases.json` proves it. The same answers of Open Library, a few
recorded and many made up, go through the server's code
(`tests/Legivum.Intake.UnitTests/PhoneLookupTests.cs`) and the phone's
(`bookLookup.unit.test.ts`), and questions and results must be equal. After a wanted
change of the server's rules:

1. Run the server's test once with `LEGIVUM_WRITE_PHONE_ANSWERS=1`, and look at what
   changed in the file.
2. Change the phone's side until its test passes.

Tests never ask the real service.

## The backup file

A plain ZIP file without compression:

- `legivum.json`: the format's name and version, when it was saved, how many records of
  each kind there are, and the records;
- `pictures/NAME.jpg`: each picture, under the name its record uses.

It is not encrypted. The app reads a new file back completely before it offers to save
it. A file to restore is checked the same way: every part has the right checksum, each
record is there once, the counts fit, and nothing points to something missing. Only then
does it take the place of what is on the phone: new pictures first, then all records in
one step, old pictures last. When that stops in the middle, the phone has either all of
the old books or all of the new ones.

A change that older apps would misread needs a higher `VERSION` in
`src/local/backup/backup.ts`, and the app must keep reading the older versions.

## Moving to a server

**What a server adds** in the account menu leads to four pages:

![Four screens in Turkish: signing in and the backup, what will go, copying, and both counts beside each other](images/move-to-server.webp)

1. The server, and a backup file before anything else.
2. What will go. Each library of the phone becomes a new one at the server that only its
   owner sees; nothing that is there is touched. The books to read go to the end of the
   list there. If both sides have a goal for the same year, the person chooses.
3. Copying. Books can be looked at meanwhile but not changed. When it is stopped or the
   connection breaks, changing works again, and going on also sends what changed since.
4. Both counts beside each other, read back from the server. Only when nothing is missing can
   the person go on with the server. Photos are compared by whether they are there and by their
   proportions, because the server writes them anew.

Until then **Take back** removes from the server what this copying added and nobody changed or
used since. Afterwards the old copy stays on the phone for 30 days, and goes only when the
person says so. Choosing **On this phone** again after disconnecting the server opens it.

Books waiting for review are not copied, and a session of the timer arrives as one that was
entered by hand. The server must be version 0.4 or later.

### How it works

`src/local/move` keeps, beside the books, what the server last said it has of each record.
`steps.ts` compares the two and names the next request; the answer changes what is known, and the
next step follows from that alone. So it does not matter where a copying broke off or what
was changed since. A request is written down before it is sent: after a lost answer the same one
goes again. The server adds nothing twice, because every request carries an ID that stays the same
or the revision it expects.

A record that somebody changed at the server meanwhile is left to them, and the last page
says how many there are. `takeBack.ts` names every record with its revision; see
[change-recipes.md](change-recipes.md#a-library-copied-from-a-phone).

`node scripts/local/tryMove.ts ADDRESS SESSION.json` walks all of it against a fresh, throwaway
server with 300 invented books: broken connections, lost answers, a closed app, the comparison, and
taking back in the middle and at the end.

A new field of a book, a reading or a note belongs in `steps.ts` too, or the move leaves it
behind without a word.

## Not there yet

- Categories, the Goodreads import, tidying names and
  the table files of _Download your data_.
- Looking books up anywhere but at Open Library:
  - The union catalogue of Turkish libraries allowed few lookups from Legivum servers.
    Many phones asking by themselves are something else and need permission first. Its
    place in `internet/bookLookup.ts` is empty until then.
  - Library catalogues speak Z39.50, which a web view cannot; they stay with the server.
