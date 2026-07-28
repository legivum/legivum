# Contributing to Legivum

Thank you for helping build Legivum. The repository is currently private and
not yet accepting public contributions. This contract applies to invited
contributors now and will remain the baseline when the repository opens.

## Ground rules

- Communicate in English in code, documentation, commits, issues, and pull
  requests maintained by the project.
- Read [AGENTS.md](AGENTS.md) before making changes.
- Keep each change bounded to one verifiable outcome.
- Open a short-lived branch and submit every normal change through a pull
  request. Do not push directly to `main`.
- Use an English imperative pull request title such as
  `feat(catalog): add edition lookup`.
- Add or update automated tests at the level that proves the behavior.
- Preserve unrelated work and avoid drive-by dependency or formatting churn.

## Developer Certificate of Origin

Legivum uses the [Developer Certificate of Origin 1.1](https://developercertificate.org/)
and does not require a Contributor License Agreement at this stage.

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
