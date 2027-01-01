# One layer on the phone

Design for using Legivum with and without a server through the same part of the app. It
extends [phone-only.md](phone-only.md). What is built so far stands at the end.

## The idea

The version with a server is the version without one, plus a sender. Screens send the
requests they always sent. The layer in `apps/web/src/local` stands between them and the
server:

- **With a connection** the server answers a question, and the layer keeps the answer.
  Nothing gets slower: there is no extra request before the answer.
- **Without one**, or when the server does not answer within four seconds and the phone
  knows the answer, the phone answers from what it kept.
- **A change** is carried out on the phone first, by the rules that are proven equal to
  the server's. The changed records and an entry in the queue are stored in the same
  commit. Then the sender sends it. With a connection the screen waits for the server's
  word, as before; without one, or after four seconds of silence, it goes on with the
  phone's answer.

The server has the last word. No change is dropped silently.

## Four kinds of operations

Every operation of the API has exactly one kind in `apps/web/src/local/operationKinds.ts`.
An operation that is missing there does not compile, and a test compares the list with the
contract.

| Kind     | What                                                                                     | On the phone                                                                                                                       |
| -------- | ---------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| personal | readings, timer, ratings, notes, the list of books to read, goals                        | answers and queues                                                                                                                 |
| library  | books, copies, places, covers, categories: other members see them too                    | alone: answers. With a server: after 0.4; rights and conflicts are then checked again when a change is sent                        |
| internet | looking a book up by its ISBN or by words                                                | with a server: the server asks, it has more sources. Alone: the phone asks an outside catalogue, if its owner agreed. Never queued |
| server   | members, invitations, assistants, sign-in, the shared catalogue, later everything social | never in the layer, never queued, hidden without a server                                                                          |

A server operation may point to a personal record. A personal record never depends on one,
so it stays whole when the server goes away.

## What is kept, and how it stays fresh

One store for each account on each server: natively a SQLite file of its own, in browsers
a table in the database that holds the saved books of that account, so that deleting and
counting what waits cover it too. The phone without a server keeps its present file. A
store opens only for a signed-in account, or for one that may open its saved copy; the
rules of [offline.md](offline.md) about the access lease are unchanged. In a browser one
tab at a time changes the records, and tells the others.

- At the first start with a connection, and then at most every fifteen minutes, the layer
  fetches the list of readings, everything about the open ones, and their sessions.
- In the same way it fetches the list of books to read, every note (any of them may be
  searched for) and the goal of this year, in December also of the next.
- Every answer a screen gets in between renews the same records.
- A finished reading nobody opened on this phone is in the list but its page needs a
  connection. The page says so, as today.
- How many books were finished in a year is the server's count, and what the waiting
  changes add to it. The phone does not know every old reading well enough to count.
- Ratings are not fetched as a list: the phone learns them with readings. Whether a book
  was read or rated, where a screen asks for many books at once, stays the server's
  answer, in which only the works changed here are replaced.
- Records with a waiting change are not overwritten by an answer of the server. They are
  renewed when the queue has nothing more about them.

## The queue

An entry holds the request to send, which record it is about, when it was made, and how
the records looked before it. Entries are sent in order. One that fails stops only later
entries about the same record.

| The server says        | What happens                                                                                                                                             |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| done                   | the entry goes, in one commit with what the answer tells                                                                                                 |
| nothing, 408, 429, 5xx | it waits: 2 seconds, then twice as long each time, up to 5 minutes; a new connection, opening the app and a new change start at once                     |
| 401                    | the session has ended. Everything waits for the next sign-in of this account                                                                             |
| 409 and other refusals | first the layer looks at the server's record: the change may have arrived with its answer lost. If it did, the entry is done. Otherwise it is a conflict |

Nothing is written twice: progress carries the number of its operation, readings and
sessions and notes carry ids made on the phone, a new entry of the list an idempotency
key, and every other change names the revision it was made on, which a repeated one no
longer fits.

The server gives an entry of the list its own id, and a server from before these ids (0.3)
does so for readings too. The layer then takes the server's id over into every record and
entry, and still understands a screen that says the older one.

The list of books to read is one thing in the queue, because its order belongs to all of
it. Finishing a book takes it off the list on the phone at once, but that is the server's
doing: it is not sent, and a refused finish does not hold the list back.

## Conflicts

A conflict is a change whose record somebody changed meanwhile, on another device or in a
browser. The app asks which one stays and shows what was changed; for a page,
a rating, a goal and a note also what the server has. Any other refusal, for example
because the book is no longer open to the account, is called what it is: the server did
not accept the change, and it is only on this device. The person chooses:

- **Keep mine**: it is made again on top of the server's present record. A note that was
  deleted elsewhere is written again.
- **Discard**: the phone takes the server's record. Later changes to the same record go
  with it, and the app says how many.

While the screen still waits for the answer and nothing builds on the change, a refused
one is taken back at once and the screen says so, as before this layer.

### Two timers

Only one timer runs for an account. When the phone comes back with its own and another one
runs at the server, **neither is stopped and nothing is asked**:

- The timer on the phone goes on. It stays in the queue.
- When it is stopped, it is sent as a finished session with its real times. The server
  allows sessions that overlap and says so.
- The other timer is not touched. The phone shows that it runs.

The reason: a running timer is the one thing nobody can enter again from memory, and a
session too many is easy to delete.

Times are the phone's own, as instants. The timer counts from its stored start, so it is
right after the app was closed. A clock that was set back cannot end a session before it
began.

The server refuses a start or an end that lies in its future, which a phone with a fast clock
writes down. So the layer learns from the `Date` header of the answers how far that clock is
off, and moves the start and the end of a timer by what it was off when each was written down:
the length stays right, also when somebody sets the clock in between. The header tells whole
seconds, so two seconds count as nothing; a moment the server then still refuses is sent as
its present. An end never goes out before the start the server has.

## What is said about it

Sending is the app's work, not the person's. Nobody has to think about what is sent when:

| State                                            | What is shown                                     |
| ------------------------------------------------ | ------------------------------------------------- |
| no connection, changes wait                      | only a small sign in the header                   |
| the connection is back, changes are on their way | nothing                                           |
| the same was changed elsewhere too               | a notice that asks which one stays                |
| a change was refused                             | a notice that says so plainly                     |
| a connection, and something waits for over a day | a short notice, once it had a moment to be sent   |
| signing out while something waits                | a question that says how many stay on this device |

The sign says in a few words, when it is touched, what works and what does not. It stands
for a session the server has not confirmed as well as for a server that stopped answering:
a request failed, a question about readings is open for eight seconds, or the device says
that it has no network. Only an answer of the server takes it away; while it is there and
the app is open, the app looks for the server every twenty seconds.

**Sync** in the account menu tells more to whoever asks: when this device and the server
last had the same, what waits, and a way to try now. Without a server it is not there.

A page that cannot be shown without a connection says that it needs one and opens by
itself when the connection is back. It offers to try again only when the server could be
asked and something failed. The page of a book leads to its reading, which works.

## Signing out, another account, lost access

- **Signing out** closes the store. Waiting changes stay in it and are sent after the next
  sign-in of the same account on the same server. The app says how many wait before it
  signs out.
- **Another account or server** has another store. It neither sees nor sends them.
- **Deleting one's data on the device** deletes the store too, and says first how many
  changes the server has not received.
- **Lost access** to a library does not touch readings: they belong to the person. A start
  for a book the account can no longer open is refused and becomes a conflict.
- **An account that was removed** cannot sign in, so its store is never opened again.

## The older waiting list

Progress that waits in the former list (`readingProgressOutbox`) is taken over when the
store is first opened: into the queue, and only after that commit is it removed there. An
interruption in between repeats the step; the number of the operation makes that harmless.

## What the server needs

Additive, each optional:

- `POST /readings`: `readingId` and `attemptId`. Repeating it returns what it began.
- `POST /reading-sessions`: `sessionId` and `startedAt`. Repeating it returns that session.
- `POST /reading-sessions/{id}/stop`: `endedAt`.

Times in the future are refused. Somebody else's id is a conflict.

## Room for later

Adding and editing books without a connection comes after 0.4. The queue knows nothing
about readings in particular, and books already have ids, revisions and idempotency keys,
so it needs no other format. Moving from a phone to a server does not use it: the queue
keeps every record before and after a change, which is too much for all books at once. It has
[steps of its own](phone-only.md#moving-to-a-server).

## What is built so far

Readings, progress, the timer, sessions, ratings, notes, the list of books to read and
goals go through the layer on every screen, in the app and in the browser (`apps/web/src/local/layer`):

- `serverDoor.ts` stands in both ways of signing in. Until the records are open, questions
  go straight to the server and their answers are learned afterwards; only what the layer
  has to do with ever waits for it.
- `ServerLayerProvider.tsx` opens the layer with the saved data of the account and closes
  it with it.
- `serverLayer.ts` holds the questions, the queue, the sender and the conflicts. It is
  tested against the phone's own rules as a server that goes away, loses answers, gives
  its own ids or has another timer running.
- `app/shell/OfflineSign.tsx` and `app/shell/Sync.tsx` say what there is to say about it.
  `serverDoor.ts` knows whether the server answers; screens ask with `useIsOffline`, and
  show `LoadFailure` or `PartFailure` from `offline` for what did not load.
