# Use Legivum from your own program or device

With an access key, a program of your own can list your books, see what you are
reading and run the reading timer. A small device needs no more than Wi-Fi, HTTPS with
certificate checking, and a place to keep its key.

An AI assistant has a better way in: [connect it](assistants.md) instead.

## Get a key

1. Open the account menu and choose **Assistants**, then **Create key**.
2. Give it the name of the program or device, and choose what it may do. For a
   device in a book choose **Bookmark**: it sees what you are reading and your list
   of books to read, and runs the timer. It may note the page only if you also set
   **Readings and ratings** to **Change**.
3. Enter your password and copy the key. It is shown only once.

A key works for 7, 30, 90 or 365 days, never longer. Then you create a new one and
put it into the program or device. A key never gains a permission later.

## The first request

Send the key in the `Authorization` header, and nowhere else. A key in the address
is not accepted, because addresses end up in logs.

```bash
LEGIVUM=https://books.example.org
KEY=legivum_key_...

curl --fail-with-body "$LEGIVUM/api/v1/programs/readings" \
  --header "Authorization: Bearer $KEY"
```

```json
{
  "items": [
    {
      "bookId": "01980000-0000-7000-8000-000000000001",
      "title": "The Dispossessed",
      "authors": ["Ursula K. Le Guin"],
      "status": "Reading",
      "startedOn": "2027-01-01",
      "progress": {
        "value": 84,
        "unit": "Page",
        "at": "2027-01-01T18:30:00+00:00"
      }
    }
  ]
}
```

Use HTTPS. At a plain `http://` address in your home network, everybody in that
network can read the key as it passes.

## What is open

Everything else in Legivum is closed to keys, whatever they may do. In the
[OpenAPI document](../contracts/openapi/v1.json) the open operations name
`accessKey`; your own Legivum serves it at `/openapi/v1.json`.

| Request                                         | What it does                                      | Permissions                      |
| ----------------------------------------------- | ------------------------------------------------- | -------------------------------- |
| `GET /api/v1/libraries`                         | The libraries you can open                        | `books:read`                     |
| `GET /api/v1/programs/books`                    | Your books, or a search in them                   | `books:read`                     |
| `GET /api/v1/programs/books/{bookId}`           | One book with publisher, year and pages           | `books:read`                     |
| `GET /api/v1/programs/readings`                 | The books you are reading now or have paused      | `reading:read`                   |
| `GET /api/v1/programs/to-read`                  | Your list of books to read, in your order         | `lists:read`                     |
| `GET /api/v1/programs/session`                  | The reading session that runs now, or `null`      | `reading:read`                   |
| `POST /api/v1/programs/session/start`           | Starts the timer                                  | `sessions:write`, `reading:read` |
| `POST /api/v1/programs/session/stop`            | Stops it                                          | `sessions:write`, `reading:read` |
| `POST /api/v1/programs/sessions`                | Hands in a session that was timed while offline   | `sessions:write`, `reading:read` |
| `POST /api/v1/programs/books/{bookId}/progress` | Notes the page or the percentage you have reached | `reading:write`, `reading:read`  |

On the page for keys, `books:read` is **Books: See**, `reading:read` and
`reading:write` are **Readings and ratings: See** and **Change**, `lists:read` is
**To read: See**, and `sessions:write` is **Reading timer: Change**.

A key opens what your account can open at that moment, by the same rules. None of
the answers under `/programs` has a note, a quote, a place, a category or a rating,
not even for a key that may see them.

A key can never delete anything here, and it cannot touch accounts, members,
invitations, passwords or other keys, export everything or restore a backup.

## Books

```bash
# The first ten by title. sort is newest when you leave it out.
curl --fail-with-body "$LEGIVUM/api/v1/programs/books?sort=title&limit=10" \
  --header "Authorization: Bearer $KEY"

# A search in title, author, translator and ISBN
curl --fail-with-body --get "$LEGIVUM/api/v1/programs/books" \
  --data-urlencode "query=le guin" \
  --header "Authorization: Bearer $KEY"
```

`limit` is 1 to 50. When there are more books, the answer has a `nextCursor`: send
it as `cursor`, with the same other values, for the next page. `libraryId` keeps to
one library. The list of books to read has `skip` and `limit` (1 to 100) instead,
and answers with `nextSkip`.

## The timer

The examples read the answers with [jq](https://jqlang.org). One session runs at a time. If one runs already, for example from the app, `start`
starts nothing, answers `"changed": false` and shows that one.

```bash
# bookId of a book you are reading. Send {} for a session without a book.
BOOK=$(curl --fail-with-body --silent "$LEGIVUM/api/v1/programs/readings" \
  --header "Authorization: Bearer $KEY" | jq --raw-output '.items[0].bookId')

curl --fail-with-body "$LEGIVUM/api/v1/programs/session/start" \
  --header "Authorization: Bearer $KEY" \
  --json "{\"bookId\": \"$BOOK\"}"

# The one that runs now
SESSION=$(curl --fail-with-body --silent "$LEGIVUM/api/v1/programs/session" \
  --header "Authorization: Bearer $KEY" | jq --raw-output '.session.sessionId')

curl --fail-with-body "$LEGIVUM/api/v1/programs/session/stop" \
  --header "Authorization: Bearer $KEY" \
  --json "{\"sessionId\": \"$SESSION\"}"
```

If the timer began without a connection, send `start` later with a UUID of your own as
`sessionId` and with `startedAt`, at most 24 hours ago. It is then safe to repeat.

`stop` without a `sessionId` stops whichever runs. With one it is safe to repeat,
and a late request cannot stop a session you began since. If your program could not
send the stop in time, add `endedAt`, the moment you stopped reading.

A session that began and ended without a connection is handed in afterwards, also
while another one runs. Make a UUID for it and keep it until Legivum has answered:
sending the same one again records nothing new.

```bash
curl --fail-with-body "$LEGIVUM/api/v1/programs/sessions" \
  --header "Authorization: Bearer $KEY" \
  --json "{
    \"sessionId\": \"$(uuidgen)\",
    \"bookId\": \"$BOOK\",
    \"startedAt\": \"2026-12-31T20:00:00Z\",
    \"endedAt\": \"2026-12-31T20:45:00Z\"
  }"
```

A session ends after it starts, and no time lies in the future: a device needs the
right time from the internet before it sends one. A session handed in lasts at most 24
hours.

## The page

```bash
curl --fail-with-body "$LEGIVUM/api/v1/programs/books/$BOOK/progress" \
  --header "Authorization: Bearer $KEY" \
  --json '{"page": 97}'
```

Send `{"percent": 40}` instead for a book without pages. What the latest progress
already says is not noted twice.

## Python

Needs nothing but Python itself. Give it the address and the key as `LEGIVUM` and
`KEY` in the environment.

```python
import json
import os
import urllib.error
import urllib.request


def legivum(path, body=None):
    request = urllib.request.Request(
        os.environ["LEGIVUM"] + "/api/v1/programs" + path,
        data=None if body is None else json.dumps(body).encode(),
        headers={
            "Authorization": "Bearer " + os.environ["KEY"],
            "Content-Type": "application/json",
        },
    )
    try:
        with urllib.request.urlopen(request, timeout=10) as answer:
            return json.load(answer)
    except urllib.error.HTTPError as error:
        problem = json.load(error)
        raise SystemExit(f"{error.code} {problem['code']}: {problem['title']}")


for reading in legivum("/readings")["items"]:
    progress = reading["progress"]
    print(reading["title"], "-", progress["value"] if progress else "no page yet")

started = legivum("/session/start", {})
print("The timer runs since", started["session"]["startedAt"])
stopped = legivum("/session/stop", {"sessionId": started["session"]["sessionId"]})
print("Read for", stopped["session"]["durationSeconds"], "seconds")
```

## Limits

Each key has its own room, shared with `/mcp` if you use it there too:

- 120 requests a minute, and 6 at the same time
- 10 timer changes a minute and 200 a day
- 30 changes of readings, such as the page, a minute and 300 a day

Above that the answer is `429` with the seconds to wait in `Retry-After`. Legivum
writes each change into its security log with the key that made it, but not the
book.

## Errors

Errors are [problem details](https://www.rfc-editor.org/rfc/rfc9457) in JSON. Go by
`code`; the words of `title` may change.

| Status | `code`                                                           | Meaning                                                |
| ------ | ---------------------------------------------------------------- | ------------------------------------------------------ |
| 400    | `legivum.programs.invalid`                                       | A value is not possible; `title` says which            |
| 400    | `legivum.programs.two_identities`                                | The request carries a browser session beside the key   |
| 401    | `legivum.programs.key_invalid`                                   | The key is wrong, has ended or was revoked             |
| 401    | `legivum.programs.key_required`                                  | There is no key in the `Authorization` header          |
| 403    | `legivum.programs.permission_missing`                            | The key lacks a permission; `title` names them         |
| 403    | `legivum.programs.closed_to_keys`                                | This address is not open to keys                       |
| 404    | `legivum.programs.book_not_found`                                | No library of yours has this book                      |
| 409    | `legivum.programs.not_reading`                                   | You are not reading this book now; begin it in Legivum |
| 409    | `legivum.programs.no_session`                                    | No such session runs                                   |
| 409    | `legivum.programs.changed_meanwhile`                             | Somebody changed it in this very moment; look again    |
| 429    | `legivum.programs.rate_limited`, `legivum.programs.change_limit` | Too much at once; wait for `Retry-After` seconds       |

After `401` and `403` stop and tell the person: repeating the request does not help.
After no answer, `429` or `5xx`, try again later.

## Keep it safe

- Use one key for each program or device, with no more permissions than it needs.
- Keep the key out of the code you share. Put it into the environment or into a file
  that Git ignores.
- If a device is lost, choose **Revoke** on the **Assistants** page. It works at the
  next request. The page also shows when each key was last used.
- Resetting your password ends every key.
