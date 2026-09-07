import { describe, expect, it, vi } from "vitest";

import type { IntakeDraftV1 } from "../../offline";
import type { LegivumApiClient } from "../../shared/api/apiClient";
import { addAllReadyDrafts, hasQueuedIsbn } from "./batchIntake";

describe("continuous intake", () => {
  it("recognizes a canonical ISBN anywhere in a 50-item queue", () => {
    const drafts = Array.from({ length: 50 }, (_, index) =>
      draft(index, index === 37 ? "978-0-14-044914-3" : null),
    );

    expect(hasQueuedIsbn(drafts, "9780140449143")).toBe(true);
    expect(hasQueuedIsbn(drafts, "9780140446364")).toBe(false);
  });

  it("submits ready drafts sequentially and preserves every partial result", async () => {
    let active = 0;
    let maximumActive = 0;
    let attempt = 0;
    const post = vi.fn(async () => {
      active += 1;
      maximumActive = Math.max(maximumActive, active);
      const current = attempt++;
      await Promise.resolve();
      active -= 1;
      return current === 1
        ? { data: undefined, response: { status: 503 } }
        : { data: { id: crypto.randomUUID() }, response: { status: 201 } };
    });
    const client = { POST: post } as unknown as LegivumApiClient;
    const stored: IntakeDraftV1[] = [];
    const drafts = [
      draft(0),
      draft(1),
      { ...draft(2), status: "Added" as const },
      draft(3),
    ];

    const result = await addAllReadyDrafts(client, drafts, (value) => {
      stored.push(value);
      return Promise.resolve(true);
    });

    expect(result).toEqual({ added: 2, failed: 1 });
    expect(post).toHaveBeenCalledTimes(3);
    expect(maximumActive).toBe(1);
    expect(stored.map((item) => item.status)).toEqual([
      "Added",
      "Ready",
      "Added",
    ]);
    expect(stored[1]?.failureKind).toBe("error");
  });

  it("continues when persisting one result fails", async () => {
    const client = {
      POST: vi.fn(() =>
        Promise.resolve({
          data: { id: crypto.randomUUID() },
          response: { status: 201 },
        }),
      ),
    } as unknown as LegivumApiClient;
    let saves = 0;

    const result = await addAllReadyDrafts(client, [draft(0), draft(1)], () =>
      Promise.resolve(++saves !== 1),
    );

    expect(result).toEqual({ added: 1, failed: 1 });
    expect(saves).toBe(2);
  });
});

function draft(index: number, isbn: string | null = null): IntakeDraftV1 {
  const suffix = index.toString(16).padStart(12, "0");
  return {
    id: `01989d56-e1db-4d8f-8f38-${suffix}`,
    version: 1,
    libraryId: "01989d56-e1db-7d8f-8f38-4f4b5ec04de7",
    idempotencyKey: `01989d56-e1db-4d8f-9f38-${suffix}`,
    source: "Manual",
    status: "Ready",
    failureKind: null,
    createdAt: index,
    updatedAt: index,
    book: {
      title: `Book ${String(index)}`,
      authors: [],
      isbn,
      format: "Print",
      copyMedium: "Physical",
      hideFromPublic: false,
      locationId: null,
    },
  };
}
