# Testing

Legivum uses one layered test harness across the .NET API and React client.
Tests must be deterministic, must not depend on execution order, and must not
silently contact external services.

## Test layers

| Layer | Tooling | Purpose |
| --- | --- | --- |
| Pure frontend | Vitest in Node.js | Logic that does not require a DOM |
| Browser component | Vitest Browser Mode, Playwright Chromium, Testing Library | Components and browser API boundaries |
| Story | Storybook, Vitest addon, accessibility addon | Isolated UI states, interactions, and blocking accessibility checks |
| API integration | xUnit and `WebApplicationFactory` | Real ASP.NET routing, middleware, OpenAPI, and Problem Details |
| Persistence integration | xUnit and Testcontainers | Real PostgreSQL schema and concurrency behavior |
| User journey | Playwright | Production frontend build in Chromium, Firefox, and WebKit at desktop and narrow viewports |

The fast frontend command includes the Node, browser component, and Storybook
projects:

```bash
./scripts/legivum test-fast
```

Run backend integration tests with:

```bash
./scripts/legivum test-integration
```

This command runs both the API integration project and the real PostgreSQL
integration project. Docker must be available for the PostgreSQL project.

## Browser prerequisites

Install the exact browser binaries managed by the pinned Playwright version:

```bash
corepack pnpm --filter @legivum/web exec playwright install chromium firefox webkit
```

Linux hosts also need Playwright's browser system dependencies. Install them
using the package-management policy appropriate for your machine, or use the
official Playwright container shown below. `bootstrap` intentionally does not
download browsers or modify operating-system packages.

Run all desktop and narrow-viewport journeys:

```bash
./scripts/legivum test-e2e
```

For a host without the required browser libraries, run the exact pinned
Playwright environment from the repository root:

```bash
docker run --rm --init --ipc=host --network host \
  --user "$(id -u):$(id -g)" \
  -e HOME=/tmp -e CI=1 \
  -v "$PWD:/work" -w /work/apps/web \
  mcr.microsoft.com/playwright:v1.62.0-noble \
  ./node_modules/.bin/playwright test
```

Run the interactive component catalog locally with:

```bash
corepack pnpm --filter @legivum/web storybook
```

The catalog is then available at `http://127.0.0.1:6006`.

## Network and failure policy

- Browser component tests use Mock Service Worker with
  `onUnhandledRequest: error`. Add an explicit handler for every intended API
  request.
- E2E tests may access only the local Vite preview server.
- Tests use zero retries. Fix nondeterminism instead of masking it.
- Do not add real sleeps. Wait for an observable state or an explicit
  completion signal.
- Playwright captures traces, screenshots, and videos only on failure. These
  diagnostics and generated Storybook output are ignored by Git.
- A missing test project or browser is a failure, not a passing skip.

## Writing tests

Use these filename conventions:

- `*.unit.test.ts` for pure Node.js tests;
- `*.browser.test.ts` or `*.browser.test.tsx` for real-browser component tests;
- `*.stories.tsx` for Storybook interaction and accessibility tests;
- `*.spec.ts` under `apps/web/e2e` for Playwright user journeys.

Prefer behavior visible through public APIs, accessible roles, and user
actions. Keep fixtures synthetic and local. Production code must never expose
test-only routes or bypasses.

Every work item declares its required semantic commands in
`.legivum/verification/WORK-ITEM-ID.json`. Before handoff, run:

```bash
./scripts/legivum verify-work-item WORK-ITEM-ID
```

The resulting summary under `artifacts/verification` must refer to the exact,
clean revision being handed off.
