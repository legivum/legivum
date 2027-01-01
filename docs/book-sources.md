# Where book details come from

When you add a book, Legivum looks for its details in this order:

1. the shared catalog of your own instance;
2. a library catalogue, if you configured one;
3. the [union catalogue of Turkish libraries](https://toplukatalog.tr), for
   Turkish books;
4. [Open Library](https://openlibrary.org).

It can look up an ISBN, or search by words from the cover. A cover search
tolerates a few misread letters, so text read by a camera usually works. Every
result is a suggestion: you choose the book and can correct it before it is
added.

A whole list from another program is [imported](import.md) without asking these
sources.

## Photograph a book

On **Add books**, photograph the front cover. The text on it is read in your
browser or phone, not on a server, and searched as above. Pick the right book
and it is added; the photo becomes its cover unless you say otherwise.

The printing, year, page count, translator and ISBN are often only printed
inside. Photograph the copyright page to fill them in: its ISBN also finds the
exact edition. If no catalogue knows the book, the details from that page start
a draft you can complete. The photo of the page is not stored.

The camera needs HTTPS or a loopback address. Elsewhere, choose a photo instead.

## Add a library catalogue

Open Library knows many titles but often lacks the translator, the printing or
the page count. Library catalogues have them, and many libraries let other
programs search theirs through Z39.50, a standard protocol for that purpose.
Legivum asks one such library when you name it in `.env`:

| Variable                           | Meaning                             |
| ---------------------------------- | ----------------------------------- |
| `LEGIVUM_LIBRARY_CATALOG_NAME`     | Name shown next to its suggestions  |
| `LEGIVUM_LIBRARY_CATALOG_HOST`     | Host name or address                |
| `LEGIVUM_LIBRARY_CATALOG_PORT`     | Port, usually `210`                 |
| `LEGIVUM_LIBRARY_CATALOG_DATABASE` | Database name the library publishes |

The library must return MARC 21 records in Unicode. Use only a service that the
library publishes for other clients, and follow its terms. For Turkish books,
Koç University's library publishes its settings in its
[help pages](https://libanswers.ku.edu.tr/faq/177631).

No library is configured by default, so that installations do not all depend on
the same one. Restart the application after changing these values.

## The union catalogue of Turkish libraries

ULAKBİM's Ulusal Toplu Katalog searches many university and research libraries
at once. It often knows a Turkish book soon after it is published. Its operator
allows lookups from Legivum as long as they are neither bulk nor intensive, so
Legivum asks it as little as possible:

- an ISBN only if it was issued in Turkey (978-605, 978-625, 978-975, 978-9944);
- words only if the other sources did not recognize the book;
- one page for one book, at most one request per second.

The catalogue has no interface for programs. Legivum reads its web pages, so a
change to the site can stop this source; the others keep working. To stop asking
it, set `LEGIVUM_TURKISH_UNION_CATALOG=false` in `.env` and restart.

## What is sent

The server sends the ISBN, or the words of the search, to the sources above. It
does not send your name, your account, your library or any photo. Z39.50 is not
encrypted, so someone on the network path could see the words. Lookups start at
most once per second for each source, across all users of the instance. The
answers are not stored; only the book you add is saved.

## A phone without a server

The Android app [without a server](phone-only.md) has nobody to ask for it, so it asks
Open Library itself, after its owner agreed and only there. Everything above about other
catalogues needs a server.

Open Library's own rules for programs were read on 1 January 2027:
[the API page](https://openlibrary.org/developers/api) (as of 14 December 2026),
[covers](https://openlibrary.org/dev/docs/api/covers),
[search](https://openlibrary.org/dev/docs/api/search) and
[licensing](https://openlibrary.org/developers/licensing).

| They ask                                                                           | The app                                                                                                      |
| ---------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| to serve people who look something up, not to be the data store of another service | asks only when somebody scans, types or photographs a book                                                   |
| to name the program in the `User-Agent`, with a mail address for regular use       | names Legivum and this project's page; it has no mail address to give, so it keeps to the limit for everyone |
| at most one request a second without such an address, three with one               | leaves a second between two requests; one lookup takes one to four                                           |
| to keep answers                                                                    | keeps them for ten minutes, in memory                                                                        |
| no bulk downloads, no hundreds of single books                                     | has no way to look up a list                                                                                 |
| not to crawl covers; a link back is welcome                                        | takes no covers, as the server; each result links to its record                                              |

They claim no rights of their own over the data, and say that parts of it may have others.
If many people use the app this way, the project should register with them and get an
address of its own. Read the pages again before changing how the app asks.

The Turkish public library catalogue (`koha.ekutuphane.gov.tr`) is switched off:
since 2026 it asks visitors to prove that they are human, and Legivum does not
work around such checks.
