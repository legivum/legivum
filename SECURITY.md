# Security policy

## Supported versions

Legivum has no released or supported version yet. Security work still follows
responsible disclosure and receives priority during foundation development.

## Reporting a vulnerability

Do not open a public issue or discussion for a suspected vulnerability.

Use GitHub's private security advisory form for this repository:

<https://github.com/legivum/legivum/security/advisories/new>

Include only the information needed to reproduce and assess the issue:

- affected revision or version;
- expected and observed behavior;
- minimal reproduction steps;
- security and privacy impact;
- any known workaround.

Do not include real user data, production credentials, access tokens, private
keys, or unrelated secrets. If the advisory form is unavailable, contact a
repository owner through an already established private channel and request a
secure reporting path before sending exploit details.

## Response expectations

The project will acknowledge a valid private report, assess severity and
affected boundaries, coordinate a fix and regression test, and agree on
disclosure timing with the reporter. Exact response-time commitments will be
published before the first supported release.

Security fixes are not complete without a test that detects the vulnerability
class. Authentication, authorization, privacy, destructive migration, sync,
backup/restore, file upload, and secret-handling changes receive heightened
review.
