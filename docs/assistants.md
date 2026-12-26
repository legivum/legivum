# Connect an AI assistant

An assistant such as Claude can look at your Legivum library: which books you
own, what you are reading and what you have read. You can then ask it for the
next book to read from your own shelf, or how your reading year went.

An assistant reads what you allow. The only thing it can change is your **To
read** list, and only if you tick that as well. It cannot change your library,
copies, readings, ratings or settings, and it never sees accounts, passwords,
invitations or backups.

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
   choose what it may read.
3. Enter your password and copy the key. It is shown only once.

| Permission              | What it opens                                                                         | At first |
| ----------------------- | ------------------------------------------------------------------------------------- | -------- |
| Books                   | Titles, authors, publisher and other details of the books in your libraries           | on       |
| Reading                 | What you are reading, your progress, what you finished and when, and your own ratings | on       |
| To read                 | Your list of books to read                                                            | on       |
| Places                  | Where a copy stands in your home                                                      | off      |
| Notes                   | What you wrote about your copies, reading sessions and the books on your list         | off      |
| Change the To read list | Adding, correcting, moving and taking off books on that list                          | off      |

A key works for 90 days unless you choose 7, 30 or 365. It opens what your
account can open at that moment, including libraries others share with you: if
you leave a library, the key can no longer see it. A key works only at `/mcp`,
not in the rest of Legivum.

## Let it change your list

With **Change the To read list**, an assistant can add a book from your library,
or one you do not have by title and author. It can correct a book that was typed
by name, move a book and take one off. With **Notes** allowed as well, it can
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

A key or connection never gains this later. To allow it, create a new key or
connect again.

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
   choose what it may read and for how long, and enter your password.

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
