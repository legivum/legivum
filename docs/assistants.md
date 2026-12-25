# Connect an AI assistant

An assistant such as Claude can look at your Legivum library: which books you
own, what you are reading and what you have read. You can then ask it for the
next book to read from your own shelf, or how your reading year went.

An assistant can only read. It cannot add, change or delete anything, and it
never sees accounts, passwords, invitations, backups or settings.

Legivum speaks the [Model Context Protocol](https://modelcontextprotocol.io)
(MCP) at one address: your Legivum address followed by `/mcp`. There is nothing
extra to install.

## Create an access key

1. Open the account menu and choose **Assistants**.
2. Choose **Create key**, give it the name of the program that will use it, and
   choose what it may read.
3. Enter your password and copy the key. It is shown only once.

| Permission | What the assistant can read | At first |
| --- | --- | --- |
| Books | Titles, authors, publisher and other details of the books in your libraries | on |
| Reading | What you are reading, your progress, what you finished and when | on |
| Places | Where a copy stands in your home | off |
| Notes | What you wrote about your copies and reading sessions | off |

A key works for 90 days unless you choose 7, 30 or 365. It opens what your
account can open at that moment, including libraries others share with you: if
you leave a library, the key can no longer see it. A key works only at `/mcp`,
not in the rest of Legivum.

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

## Other programs

Any program that supports MCP over Streamable HTTP and lets you set a request
header can connect. Give it the address and this header:

```text
Authorization: Bearer YOUR_KEY
```

A key in the address itself (`?token=…`) is not accepted, because addresses end
up in logs.

An assistant that runs on the web can reach Legivum only at a public HTTPS
address; see [how to open Legivum at your own domain](install.md#choose-how-you-open-it).
At a plain HTTP address, `/mcp` answers only on the computer itself or at the
private network address you allowed.

## Things to ask

- "Which books do I own but have not started? Suggest three for a long trip."
- "What did I finish this year, and what does that say about my taste?"
- "Do I have anything by Ursula K. Le Guin?"

## Keep it safe

- What the assistant reads goes to the company that runs it. Give a key only
  the permissions you are comfortable with.
- Use one key for each program, so you can revoke one without the others.
- **Revoke** on the Assistants page works at the key's next request. The page
  also shows when each key was last used.
- Resetting your password ends every key.
- After you restore a backup, a key that you revoked since that backup works
  again. Look at the Assistants page and revoke it once more.
- Titles, notes and catalogue texts can contain anything, even sentences written
  to steer an assistant. Legivum passes them on as data and tells the assistant
  so, but keep an eye on what an assistant does with other tools it has.

## What has been tried

| Client | Result |
| --- | --- |
| Claude Code 2.1.358 | Connected with the command above |
| MCP Inspector 2.20.0 | Listed and called all five tools with a key |
| Other programs that send a header | Should work, not tried |
