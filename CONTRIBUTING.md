# Contributing to Legivum

Thank you for helping build Legivum. The project is young and one person
maintains it in their spare time, so an answer or a review can take a while.

You do not need to write code to help. A
[bug report or an idea](https://github.com/legivum/legivum/issues/new/choose)
is just as welcome. Before a larger change, open an idea first, so that you do
not spend time on something that does not fit.

## Set up

You need:

- .NET SDK `10.0.100`, or a newer patch in the same
  `10.0.1xx` feature band;
- Node.js `24.18.0`;
- pnpm `11.17.0` through Corepack;
- Docker, for the tests that need a database.

Then, from the repository root:

```bash
./scripts/legivum bootstrap
./scripts/legivum verify
```

`bootstrap` checks the versions and restores the dependencies; `verify` runs the
quick checks. In PowerShell, use `./scripts/legivum.ps1`. All commands are in
[docs/commands.md](docs/commands.md), the tests in
[docs/testing.md](docs/testing.md), the structure of the code in
[docs/architecture.md](docs/architecture.md) and the steps of common changes in
[docs/change-recipes.md](docs/change-recipes.md).

## See your change in the real application

This starts a Legivum of its own at `http://127.0.0.1:8091`, with its own database.
It never touches a Legivum you use on the same computer.

```bash
stack=.claude/skills/legivum-run/scripts/review-stack.sh
$stack build        # builds your source, a few minutes the first time
$stack up
$stack setup-link   # open the link and create an account
```

After a change, run `build` and `up` again. `down` stops it and keeps its data;
`reset` deletes its data. With
`node .claude/skills/legivum-run/scripts/walk.mjs --out DIR --setup-url LINK`
instead of opening the link, a script creates the account, adds a few invented
books and saves pictures of every main screen. For a single component,
`corepack pnpm --filter @legivum/web run storybook` is quicker.

## Where to start

- [Good first issues](https://github.com/legivum/legivum/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22)
  are small and say which files they touch. Leave a comment so that nobody else
  starts the same one.
- [Another language](docs/change-recipes.md#a-new-language) for the interface needs
  little knowledge of the code.
- Questions belong in the
  [discussions](https://github.com/legivum/legivum/discussions).

AI tools are welcome; Legivum is built with them too. You answer for what you send:
read it, understand it and run the tests.

## Ground rules

- Communicate in English in code, documentation, commits, issues, and pull
  requests maintained by the project.
- Read [AGENTS.md](AGENTS.md) before making changes.
- Keep each change bounded to one verifiable outcome.
- Work on a short-lived branch, in your fork if you cannot push here, and open a
  pull request.
- Use an English imperative pull request title such as
  `feat(catalog): add edition lookup`.
- Add or update automated tests at the level that proves the behavior.
- Preserve unrelated work and avoid drive-by dependency or formatting churn.

## Developer Certificate of Origin

Legivum uses the [Developer Certificate of Origin 1.1](https://developercertificate.org/)
and does not require a Contributor License Agreement.

Sign every commit with:

```text
Signed-off-by: Your Name <your-email@example.com>
```

Git can add the line using:

```bash
git commit --signoff
```

By signing off, you certify that you have the right to submit the contribution
under the license that applies to the changed component. You retain copyright
in your contribution.

## Licenses

This is a multi-license repository. Check [LICENSE](LICENSE) before changing or
creating a component:

- server-side code is `AGPL-3.0-only`;
- client code, public contracts, SDKs, MCP integrations, and integration
  examples are `Apache-2.0`.

New published components must declare an unambiguous SPDX license. Do not add a
dependency until its license and distribution obligations have been checked.

## Pull requests

A pull request should explain:

- what changed and why;
- user, operator, API, schema, or migration impact;
- security, privacy, and performance considerations;
- tests and exact commands that passed;
- screenshots and accessibility evidence for visual changes;
- known risks or follow-up work.

Draft pull requests are welcome for early technical feedback. A change is not
complete while required checks fail, review findings remain unresolved, or a
required visual decision lacks explicit approval.

## Reporting security issues

Do not disclose a suspected vulnerability in a public issue, discussion, pull
request, or log excerpt. Follow [SECURITY.md](SECURITY.md).
