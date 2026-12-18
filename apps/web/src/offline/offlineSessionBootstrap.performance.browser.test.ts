import { cleanup, render, waitFor } from "@testing-library/react";
import { createElement, type ReactNode } from "react";
import { afterEach, expect, it } from "vitest";

import { AuthProvider, useAuth } from "../modules/identity-access";
import { apiWorker } from "../test/mocks/apiWorker";
import { authenticatedMe } from "../test/mocks/identityHandlers";

const OBSERVATIONS = 20;

function distribution(samples: readonly number[]) {
  const sorted = [...samples].sort((a, b) => a - b);
  return {
    samples: sorted.length,
    p50Ms: sorted[Math.ceil(sorted.length * 0.5) - 1],
    p95Ms: sorted[Math.ceil(sorted.length * 0.95) - 1],
  };
}

function StatusProbe({ onStatus }: { readonly onStatus: (s: string) => void }) {
  const { status } = useAuth();
  onStatus(status);
  return null;
}

function tree(children: ReactNode) {
  return createElement(AuthProvider, null, children);
}

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});

// (b) Online bootstrap: render → authenticated. The before value is measured on
// unchanged main@55a3e0f; the after value adds the session hint read and write.
it("measures the online bootstrap until the session is authenticated", async () => {
  apiWorker.use(authenticatedMe());
  const samples: number[] = [];
  for (let run = 0; run <= OBSERVATIONS; run += 1) {
    let status = "loading";
    const started = performance.now();
    render(tree(createElement(StatusProbe, { onStatus: (s) => (status = s) })));
    await waitFor(
      () => {
        expect(status).toBe("authenticated");
      },
      {
        timeout: 5000,
        interval: 1,
      },
    );
    const elapsed = performance.now() - started;
    cleanup();
    window.localStorage.clear();
    // The first observation warms up module and worker caches.
    if (run > 0) samples.push(elapsed);
  }
  const result = { onlineBootstrap: distribution(samples) };
  console.info(`M2-AUTH-001 performance ${JSON.stringify(result)}`);
  expect(samples).toHaveLength(OBSERVATIONS);
});
