# Import a book list

If you kept your books on Goodreads, you do not have to add them again. Legivum
reads the file Goodreads gives you, shows what it found, and adds the books when
you agree.

## Get the file

On a computer, open **My Books** on Goodreads, choose **Import and export**, and
press **Export Library**. Save the CSV file as it is; there is no need to open it.

In Legivum, open the library that should get the books, choose **Add book** and
then **From a Goodreads list**. You need a role that may add books.

## What happens to your books

| On Goodreads          | In Legivum                                                                               |
| --------------------- | ---------------------------------------------------------------------------------------- |
| Read, and you have it | On the shelf, with the reading in your history                                           |
| Read, and you do not  | In the archive: not on the shelf, but with its date and stars                            |
| Did not finish        | On the shelf or in the archive, as a book you set aside                                  |
| Currently reading     | On the shelf or in the archive, as a book you are in                                     |
| To read               | On your list of books to read, in the order of your Goodreads shelf                      |
| Your own shelves      | Categories, but only the shelves you choose. All members of a library see its categories |
| Date read, stars      | Yours alone                                                                              |
| Review, private notes | Your own notes on the book, seen by nobody else                                          |

Goodreads hardly ever knows whether you own a book, so Legivum asks once for the
whole list. You can change the answer for each book.

Before anything is added, the books are shown in four groups:

- **New**: not in the library.
- **Here already**: the ISBN is the same, or you said it is the same book. It is not
  added again. A reading, stars or notes you do not have yet are completed;
  what you recorded in Legivum always stays.
- **Not sure**: a book with the same name is there. It waits for your answer.
- **Left out**: rows that cannot be read, with their line in the file, and books you
  do not want.

You can import the same file again at any time, for example after the connection
broke. A book that was imported before is left as it is, also when you changed it since.
A newer file therefore adds new books but does not update earlier ones.

## What the file cannot say

- **Quarter stars.** Legivum keeps half stars, so a quarter goes up to the next half: 3.25
  becomes 3.5 and 3.75 becomes 4. The preview says so for each such book.
- **Only the year.** If you gave Goodreads only the year, its file says 1 January. Legivum
  takes 1 January as "only the year is known", also for a book you did finish on
  that day.
- **Unknown authors.** "Unknown Author" is left empty; you can fill it in before adding.
- **Missing dates stay missing.** Goodreads gives one date, also for a book read several
  times, so there is one reading.
- **Other contributors.** The file does not say who translated a book and who helped to
  write it. They are left out unless you ask to add them as authors.
- **Covers** are not in the file, and Legivum does not ask outside catalogues for
  hundreds of books at once.
- The average rating, the year a work first appeared, and what Goodreads knows
  about the purchase and condition of a copy are not taken.

The file is read in your browser or phone. The server receives the rows, not the
file, and nothing goes to anybody else.
