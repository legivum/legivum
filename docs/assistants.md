# Connect an AI assistant

An assistant such as Claude can look at your Legivum library: which books you
own, what you are reading and what you have read. You can then ask it for the
next book to read from your own shelf, or how your reading year went.

An assistant sees and changes only what you allow, area by area. Whatever you
choose, it can never delete for good, touch accounts, members, invitations or
passwords, or restore a backup.

Legivum speaks the [Model Context Protocol](https://modelcontextprotocol.io)
(MCP) at one address: your Legivum address followed by `/mcp`. There is nothing
extra to install.

There are two ways to connect one:

|                     | Access key                                       | Signing in                                                  |
| ------------------- | ------------------------------------------------ | ----------------------------------------------------------- |
| For                 | Claude Code and other programs on your computers | Claude and ChatGPT on the web, and programs that support it |
| Your Legivum may be | anywhere, even only on this computer             | at a domain with HTTPS                                      |
| You give it         | a key you copy                                   | your permission, on a page of your own Legivum              |

Both offer the same permissions, last as long as you choose, and can be ended on
the **Assistants** page.

## Create an access key

1. Open the account menu and choose **Assistants**.
2. Choose **Create key**, give it the name of the program that will use it, and
   choose what it may do.
3. Enter your password and copy the key. It is shown only once.

Each line is **Off**, **See** or, where there is something to change,
**Change**:

| Line                 | See                                                                             | Change                                            | At first |
| -------------------- | ------------------------------------------------------------------------------- | ------------------------------------------------- | -------- |
| Books                | Titles, authors, publisher, series and other details of your books              | Correct details, archive a copy and bring it back | See      |
| Categories           | The names your books are sorted by. Every member of the library sees them       | Give, take, make and move categories              | See      |
| Places               | Where a copy stands in your home. _Private_                                     | Say where a copy stands                           | Off      |
| Readings and ratings | What you are reading, what you finished and when, sessions and your own ratings | Start, note progress, finish, add past ones, rate | See      |
| Reading timer        | Seen with the readings                                                          | Start, stop and hand in a session                 | Off      |
| To read              | Your list of books to read                                                      | Add, correct, move and take off books             | See      |
| Reading goal         | Your goal for the year and how far you are                                      | Set the goal                                      | See      |
| Notes and quotes     | What you wrote about copies, sessions and your list, and quotes. _Private_      | Add and change quotes and reading notes           | Off      |

The ready-made choices set all lines at once: **Read only** is what you see at
first, **My helper** also lets it change things, and **Everything** adds the
private lines. **Bookmark** is for a small device, not for an assistant.

A key works for 90 days unless you choose 7, 30 or 365. It opens what your
account can open at that moment, including libraries others share with you: if
you leave a library, the key can no longer see it. Beside `/mcp`, a key works at the
few addresses made for [your own programs and devices](api.md), with the same
permissions, and nowhere else in Legivum.

## Let it change your list

With **To read** set to **Change**, an assistant can add a book from your library,
or one you do not have by title and author. It can correct a book that was typed
by name, move a book and take one off. With **Notes and quotes** allowed as well, it can
write and correct the note of any book on the list. The title and author of a
book in your library can be changed only in Legivum.

Each request changes one book. Nothing can clear the list. If a book is already
on it, the assistant is told so instead of adding it again. For
30 days it can put a book that was taken off back in its place. One key or
connection can make at most 20 changes a minute and 100 a day; after that the
assistant is told when it can go on.

Programs such as Claude Code normally ask you before each change. Keep it that
way: a sentence hidden in a book's description or a note could try to talk an
assistant into something you did not ask for.

## Let it write down your reading

With **Change**, an assistant can do these things, one at a time:

- **Readings and ratings:** start a book, note the page, finish, pause or give it
  up, add one you read years ago, and rate it. What you say twice is written once.
- **Reading timer:** start and stop a session. A key with this line alone, beside
  seeing the readings, is enough for a small device such as
  [a bookmark](api.md).
- **Notes and quotes:** keep a quote or a thought and change one. The notes on a
  copy and on a session stay out of reach.
- **Reading goal:** set how many books you want to finish in a year.
- **Books:** correct title, authors, publisher, pages, ISBN and the like, and
  archive a copy or bring it back. Everyone in the library sees that.
- **Places:** say where a copy stands. New places are made in the app.

Nothing here deletes anything. Where something is replaced, such as a rating, a
note or a title, the answer names what was there before, so you can ask for it
back. Legivum notes each change with the key or connection that made it, but not
the book. The same limits protect you if a program runs wild: 30 changes of
readings a minute and 300 a day, 20 and 200 for notes and for books.

## Let it sort your books

With **Categories** set to **Change**, an assistant can give your books
categories, for example "sort the books that have none". It always takes two
steps, and the server insists on them:

1. It prepares a plan: every book with its categories before and after, the new
   names it would make, and the categories it would put under another one.
   Nothing has changed yet.
2. After you agree, it carries out exactly that plan. A plan works once, for 30
   minutes, and only for the key or connection that made it. If a book or
   category of the plan changed in the meantime, nothing happens and it has to
   make a new plan.

Legivum cannot see your conversation, so it cannot check that the assistant
really asked you. Read the plan, and let your program ask before
`commit_category_changes`.

If you do not like the result, ask it to undo the plan. That works for 30 days
and leaves alone the books that got other categories since, and the categories
that were moved or used since.

Categories belong to the library: every member sees them and the change. An
assistant can change them only where you may edit books yourself. One plan holds
up to 200 books of one library, and one key or connection can carry out or undo
10 plans a minute and 40 a day. This does not use up the changes of the To read
list.

## Allow more later

A key or connection never gains a permission later, not even when a new version
of Legivum offers more. To allow it, create a new key, or disconnect the
assistant on the **Assistants** page and in its own settings and connect it
again.

## Claude Code

After you create a key, Legivum shows a command. Run it in a terminal on the
computer where you use Claude Code:

```bash
claude mcp add --scope user --transport http legivum https://books.example.org/mcp --header "Authorization: Bearer YOUR_KEY"
```

`claude mcp list` should then say that `legivum` is connected. Claude Code keeps
the key in its settings file, and your shell may keep the command in its
history.

If Legivum runs only on your own computer, this is all you need: the address
begins with `http://127.0.0.1` and nothing is opened to the internet.

If your Legivum is at a domain with HTTPS, you can do without a key: leave out
the `--header` part, run `claude mcp login legivum`, and allow it on the page
that opens.

## Claude and ChatGPT on the web

These run on their makers' computers, so they can reach your Legivum only if it
is open to the internet [at your own domain](install.md#choose-how-you-open-it).

1. Copy the address from the **Assistants** page. It ends in `/mcp`.
2. Add it as a custom connector:
   - In Claude, open [Connectors](https://claude.ai/customize/connectors), choose
     **Add**, then **Add custom connector**
     ([Claude's guide](https://claude.com/docs/connectors/custom/add-unlisted)).
   - In ChatGPT, open [Plugins](https://chatgpt.com/plugins), choose the plus
     button, then **Add custom MCP server**
     ([OpenAI's guide](https://developers.openai.com/apps-sdk/deploy/connect-chatgpt)).
3. Choose **Connect**. Your browser opens your own Legivum, which shows who is
   asking. Check the address in the question (`claude.ai` or `chatgpt.com`),
   choose what it may do and for how long, and enter your password.

Which plans may add a connector is up to Claude and ChatGPT, and may change.

Legivum has no list of approved assistants. An assistant names itself with a web
address, and Legivum reads a short description from there, over HTTPS and only
from public addresses. That is why your server needs to reach the internet for
this step. The name in the description is the assistant's own claim, so go by the
address.

If a reverse proxy of your own stands in front of Legivum, it has to pass on
`/mcp`, `/connect/` and `/.well-known/` as well.

## Other programs

Any program that supports MCP over Streamable HTTP and lets you set a request
header can connect. Give it the address and this header:

```text
Authorization: Bearer YOUR_KEY
```

A key in the address itself (`?token=…`) is not accepted, because addresses end
up in logs.

At a plain HTTP address, `/mcp` answers only on the computer itself or at the
private network address you allowed.

## Things to ask

- "Which books do I own but have not started? Suggest three for a long trip."
- "What did I finish this year, and what does that say about my taste?"
- "Do I have anything by Ursula K. Le Guin?"
- "Put the first of those on my list, right at the top."
- "Which of my books have no category? Suggest some and show me the plan."
- "Put Ethics and Metaphysics under Philosophy and show me the plan."
- "I finished it yesterday, four and a half stars."
- "I read these five in 2015; write them down."
- "Keep this sentence from page 84."
- "How far am I with my reading goal?"
- "Find the quotes I kept about the sea."

## Keep it safe

- What the assistant reads goes to the company that runs it. Give a key only
  the permissions you are comfortable with.
- Use one key for each program, so you can revoke one without the others.
- **Revoke** on the Assistants page works at the key's next request. The page
  also shows when each key was last used.
- **Disconnect** does the same for an assistant that signed in.
- Resetting your password ends every key and every sign-in.
- After you restore a backup, a key or sign-in that you ended since that backup
  works again. Look at the Assistants page and end it once more.
- Titles, notes and catalogue texts can contain anything, even sentences written
  to steer an assistant. Legivum passes them on as data and tells the assistant
  so, but keep an eye on what an assistant does with other tools it has.

## What has been tried

| Client                            | Result                                                                                                                                                                            |
| --------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Claude Code 2.1.358               | Connected with a key, and by signing in to a test server with HTTPS. In conversation it recommended a book, then added, corrected, moved, took off and put back books on the list |
| MCP Inspector 2.20.0              | Listed and called all five tools with a key                                                                                                                                       |
| Claude on the web                 | Connected by signing in to a real library at a domain with HTTPS, and used every tool                                                                                             |
| ChatGPT on the web                | Connected by signing in to a real library at a domain with HTTPS, and answered questions about it                                                                                 |
| Other programs that send a header | Should work, not tried                                                                                                                                                            |
