# Changelog

What changed for people who use or run Legivum, newest version first.

## Not released yet

- Use the Android app without a server: at the first start choose **On this phone**. Add
  books with photos, places, readings, stars, notes, a yearly goal and the list of books
  to read, without an account or the internet. Save everything into one backup file and bring it back on
  another phone. [How it works](docs/phone-only.md).
- Without a server the app can also look a book up by itself: scan or type the ISBN,
  type the title, or photograph the cover. It asks Open Library, and only after you
  agreed; a switch turns it off. Turkish books are often missing there, and you can go
  on by hand with what was read. A server still knows more catalogues.
- Move from the phone to a server of your own later. The app copies your books, readings,
  notes and photos, goes on after a lost connection, and compares every count before it
  changes over. You can take the copy back from the server, and the books on the phone stay
  for 30 days. The server needs this version too.
  [How it works](docs/phone-only.md#moving-to-a-server).
- Read without a connection, also when your library is on a server: start the timer,
  stop it, note the page and change a reading's status in the metro. The changes stay on
  the phone, even when the app is closed, and are sent when the server answers again. If
  the same was changed elsewhere meanwhile, Legivum shows both and asks which one counts.
  Ratings, notes, the list of books to read and the yearly goal work the same way.
  Without a server the timer and the reading days work on the phone too.
  [How it works](docs/offline.md).
- Put categories under each other, up to four levels, such as Ethics under
  Philosophy. A category also shows the books of those below it. You make, move and
  rename them on the page of categories; when you remove one, its books stay and what
  lay under it moves one level up.
- Let an assistant write down your reading: start, pause and finish a book, note the
  page, add books you read years ago, rate, keep quotes, set the yearly goal and run
  the timer. It can also correct a book's details, say where it stands and archive it.
  Each is a line of its own on the permission page, and it can delete nothing.
  [How it works](docs/assistants.md).
- An assistant that may change categories can also make and move them, as part of the
  plan it shows you. It can be undone for 30 days like the rest.
- Use Legivum from a program or device of your own. An access key can now list your
  books, what you are reading and your list, and run the reading timer, with only the
  permissions you give it. "Bookmark" is a ready-made choice for a small device that
  runs the timer. Keys you made earlier also work at the new addresses, with the
  permissions they have. [How it works](docs/api.md).
- Undo an import of a book list. Legivum shows first what would go and what stays:
  books you changed or used since are kept, and nothing that was there before is
  touched. Imports made with an earlier version cannot be undone.
  [How it works](docs/import.md#undo-an-import).

Fixed:

- On Android phones with an older web view (before version 116) reading progress was
  saved on the phone but never reached the server, and menus stayed open. A web view too
  old for the app now says what to update.

The database changes. `./legivum update` makes a backup first.

## 0.3.0

- Import the list of books you keep on Goodreads, with your dates, stars, notes and
  shelves. You see what is new, what you already have and what is not clear before
  anything is added. [How it works](docs/import.md).
- Rate books in quarter stars. Slide over the stars, or use the small buttons beside
  them. The ratings you gave stay as they are.
- When a reading session ends, one card asks where you stopped and for a note, and
  saves both. A session started by mistake can be cancelled.
- Share a quote from your notes as a picture, in four looks and two sizes. The
  picture is made on your device; your own thoughts are never in it.
- Install Legivum from the app store of a home server such as CasaOS, without a
  terminal. [How it works](docs/home-server.md).
- Let an assistant such as Claude sort your books into categories: it shows a plan,
  you agree, and it can be undone for 30 days. Assistants can also see categories,
  series, your goal for the year and, if you allow it, your quotes and thoughts. A
  new page shows for each area whether an assistant sees it or may change it.
- An empty library shows the ways to add the first books.
- The list of books to read has no limit any more, and says when a book you type is
  already on it.

Fixed:

- **On a home network without encryption the browser could do little more than sign
  in:** creating libraries, adding books, changing covers, inviting and saving
  progress did nothing. This concerned installations made with `./legivum setup --lan`
  since 0.1.0, not the Android app.
- A book being read no longer disappears from the home page when many finished books
  are recorded.
- The page of a reading shows the book's own cover, and the list of readings the day
  a book was finished instead of the day it was recorded.
- The menus on the page of all notes open again.
- The Android app no longer closes when you save a large table of your data.

The database changes. `./legivum update` makes a backup first; going back to 0.2.0
means restoring it.

Update the server before the Android app. To let an assistant you connected before do
the new things, disconnect it on the Assistants page and connect it again.

## 0.2.0

- Set how many books you want to finish in a year and see how far you are.
- Sort the books of a library into categories with names of your own, several per
  book if you like, and show one category at a time.
- Keep notes on your books: quotes, your own thoughts, and the page. Only you can
  see them. All of them are in one place, with a search.
- Open the Android app without a connection. All your books are saved on the
  phone, so you can look up in a shop whether you have one. Browsers now save the
  whole list as well.
- Your photos of covers and spines stay on the device. Pages show them at once, also
  without a connection, instead of loading them each time.
- Record a book's series and its height. Library catalogues fill them in where they
  know them. Spines on the shelf stand as tall as the book, and a series can stand
  together in its order.
- Download your books, readings, reading days, notes and to-read list as tables for
  Excel, LibreOffice or Google Sheets.
- The condition of a copy is chosen from a list, like its binding.
- Legivum's colour reaches the edges of the screen on phones, also when the phone is
  turned sideways.
- The app starts faster, because it fetches only the texts of your language.

The database changes. `./legivum update` makes a backup first; going back to 0.1.0
means restoring it.

## 0.1.0

The first release.

- Install, update, back up and restore with one command each, on a computer of
  your own.
- Add books by photographing the cover, scanning the barcode, typing the ISBN or
  filling in the details yourself.
- Photograph the copyright page to fill in the printing, year, page count and
  translator, and the spine to see the real book on your shelf.
- Browse a library as covers or as a shelf, and search all your libraries.
- Record where each copy stands, how it is bound and what condition it is in.
- Give the different spellings of one author or publisher one name.
- Follow your reading: progress, timed sessions, your own ratings, and a history
  that includes rereading. For a book read long ago, give the day, only the year,
  or no date.
- Keep a list of the books you want to read, in your own order, including books
  you do not have yet.
- Share a library by invitation, with different rights for each person.
- Let an AI assistant read your books and reading history: Claude Code with a
  key, or Claude and ChatGPT on the web by signing in, if your Legivum is open
  at a domain with HTTPS. You choose what it sees and can end it at any time. If
  you allow it, it can also keep your list of books to read.
- Open the saved book lists in the browser without a connection.
- An Android app for the same library.
- English and Turkish, light and dark.

Good to know:

- Book lists cannot be imported or exported yet. A backup is for restoring
  Legivum, not for moving to another program.
- The Android app needs a connection to start.
- It has been tried on Linux with Intel or AMD processors and on a Raspberry Pi 5. macOS has not been tried.
- The programming interface may change between versions.
