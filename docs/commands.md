# Repository commands

Legivum exposes one provider-neutral command contract for contributors, agents,
and CI. Platform wrappers are intentionally thin; command behavior lives in
`scripts/legivum.mjs`.

## Invocation

Unix:

```bash
./scripts/legivum COMMAND
```

PowerShell:

```powershell
./scripts/legivum.ps1 COMMAND
```

Through the package workspace:

```bash
corepack pnpm legivum COMMAND
```

The pinned Node.js version in `.node-version` is required. `bootstrap` also
checks the pinned .NET SDK and pnpm versions before restoring dependencies.
On Windows, the fixed Corepack `.cmd` shim is launched through `cmd.exe`
without enabling the general-purpose shell option. Manifest data cannot alter
that executable or its arguments.

## Command surface

| Command | Responsibility |
| --- | --- |
| `bootstrap` | Validate tool versions, restore .NET, and perform a frozen pnpm install without lifecycle scripts |
| `format` | Apply every formatter currently configured by a real project |
| `format-check` | Check tracked HEAD, staged and worktree whitespace plus every configured formatter |
| `lint` | Parse-check repository tooling and run configured lint targets |
| `typecheck` | Compile/type-check configured .NET and TypeScript targets |
| `test-fast` | Run tooling tests plus configured fast product tests |
| `test-integration` | Run configured API and real-infrastructure integration tests |
| `test-architecture` | Run the required backend project/source and frontend feature-boundary tests |
| `test-contract` | Run configured public contract compatibility tests |
| `test-e2e` | Run configured Chromium, Firefox, and WebKit user journeys |
| `test-migration` | Run configured fresh and upgrade migration tests |
| `test-security` | Run configured security checks |
| `test-deployment` | Run the required production image and self-host deployment checks |
| `test-performance-smoke` | Run configured bounded performance smoke tests |
| `build-production` | Build configured production artifacts |
| `verify` | Run the repository's currently applicable fast quality gate |
| `verify-work-item ID` | Run the required semantic commands declared by a public verification manifest |

CI must invoke this surface instead of reimplementing hidden command sequences.
Feature packages may add real targets behind these names; they must not create
agent-specific alternatives.

## Continuous integration

`.github/workflows/ci.yml` runs on `pull_request` and `merge_group`. Every step
that runs a gate calls this same `./scripts/legivum` surface; CI owns no
verification logic of its own. Toolchain versions are resolved from
`global.json` and `.node-version` rather than restated in the workflow, so the
two cannot drift apart.

The workflow's `required` job is the single aggregate check the `main` ruleset
binds to, reported as `ci / required` (D-117). It runs with
`if: ${{ always() }}` and fails unless every other job's result is `success`,
so a failed, skipped, or cancelled gate — or a workflow that fails to parse at
all — cannot leave the merge gate green. Enabling that ruleset is a separate
package (`M0-GOV-001`); this repository only produces the check today.

`scripts/deployment/workflow.mjs` holds every workflow file to this contract:
read-only permissions at both the workflow and job level, every action pinned
to a commit SHA, no `pull_request_target` or untrusted fork checkout, every
non-orchestration job step matching an exact `./scripts/legivum <command>`
invocation (not merely starting with one — nothing may be chained onto it)
or the narrow browser-provisioning allowlist, and a broad denylist as defense
in depth for the one job that legitimately runs free-form shell: the aggregate
itself, which cannot be reduced to a single canonical command because it
evaluates the other jobs' results. That exemption is scoped to the exact
(file, job) pair `(ci.yml, required)`, not to the job name alone, so a
same-named job in a different workflow file cannot inherit it. A separate
check cross-references `.legivum/verification/M0-CI-001.json` so a required
command silently dropped from the workflow fails the suite.

These checks run against real parsed structure, not workflow text: a pinned,
sandboxed `yq` container converts each file to JSON first, inside
`test-security`'s `auditWorkflowPolicy`, so syntax variants a text-based check
could miss — a quoted key versus an unquoted one, a flow mapping versus a
block mapping — collapse to the identical object before any policy check
runs. `scripts/tests/workflow.test.mjs` exercises the same pure functions
against hand-built fixtures for a fast, Docker-free pre-flight; the real
enforcement against the real files is what runs in `test-security`, alongside
a digest-pinned `actionlint` grammar pass so a workflow that fails to parse —
and therefore never produces a check at all — fails the gate instead of
merging silently.

The browser binary and Linux system-library prerequisites for `test-fast` and
`test-e2e`, including the pinned official container alternative, are documented
in [testing.md](testing.md).

## API contract generation

The versioned OpenAPI document and TypeScript path/schema contract are tracked
generated sources. The first-party typed client consumes that generated
contract. After changing an HTTP contract, regenerate both generated outputs:

```bash
corepack pnpm generate:api
```

The command uses the ASP.NET Core build-time document generator and the exact
generator version pinned in the workspace. It does not require a running
database and never reads a deployment connection string. Normal frontend
builds do not rewrite source files.

`test-contract` performs the same full generation in a temporary directory and
fails if either `contracts/openapi/v1.json` or the generated TypeScript contract
differs.
Generated files must not be edited by hand.

## Skipped commands

A command with no applicable project target reports `skipped` with a reason.
If at least one applicable step passes, the command passes while every
inapplicable step remains visibly `skipped` in the artifact.

`verify` may complete successfully when an inapplicable command is skipped,
because the summary preserves that fact. `verify-work-item` is stricter:

- a required command that fails makes verification fail;
- a required command that is skipped also fails;
- a manifest may explicitly list a command in `allowSkippedCommands` while a
  milestone has no applicable target.

The exception is visible in source control and in the artifact. It must be
removed when the target is introduced.

`test-architecture` is stricter at the target level: its .NET architecture
project and frontend package script are both required. If either target is
missing, the command fails instead of reporting a partial pass. The enforced
boundaries and extension rules are documented in
[architecture.md](architecture.md).

`test-security` and `test-deployment` also require real package targets. A
missing target fails instead of reporting `skipped`. Each target additionally
rejects an empty scenario/assertion set, so a placeholder process that exits
zero cannot satisfy the command contract.

## Work-item manifest

Public verification manifests live at:

```text
.legivum/verification/WORK-ITEM-ID.json
```

Schema version `1`:

```json
{
  "schemaVersion": 1,
  "workItemId": "M0-CMD-001",
  "requiredCommands": [
    "format-check",
    "lint",
    "test-fast"
  ],
  "allowSkippedCommands": []
}
```

The manifest selects semantic command names only. It cannot provide an
executable, arguments, environment variables, shell fragments, or artifact
paths. Work-item IDs must match `^[A-Z][A-Z0-9-]{2,63}$`; path traversal and
unknown commands are rejected.

## Artifact schema

Every successfully parsed command that reaches execution writes:

```text
artifacts/verification/RUN-ID/summary.json
```

Schema version `1` contains:

```json
{
  "schemaVersion": 1,
  "command": "verify",
  "workItemId": null,
  "status": "passed",
  "repositoryRevision": "full Git commit SHA",
  "repositoryDirty": false,
  "startedAt": "RFC 3339 timestamp",
  "finishedAt": "RFC 3339 timestamp",
  "durationMs": 123,
  "steps": [
    {
      "name": "tooling-tests",
      "status": "passed",
      "exitCode": 0,
      "durationMs": 42,
      "reason": null
    }
  ]
}
```

Allowed statuses are `passed`, `failed`, and `skipped`. The artifact does not
contain environment dumps, credentials, child-process output, user-authored
content, or local absolute paths. Human-readable child output remains on the
terminal. Usage errors and failures before repository state is available
report only to the terminal because a trustworthy artifact cannot yet be
created.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Command completed without a failed step and work-item skip policy passed |
| `1` | Verification or a child step failed |
| `2` | Invalid command, arguments, work-item ID, or manifest |
| `3` | Required runtime/tooling is unavailable or the artifact cannot be written |

Interrupt and operating-system termination behavior may use the platform's
standard non-zero exit code.
