import { describe, expect, it, vi } from "vitest";

import { createIsbnDetectionQueue } from "./isbnDetectionQueue";

describe("ISBN detection queue", () => {
  it("processes different detections in FIFO order while the first lookup is pending", async () => {
    let releaseFirst: (() => void) | undefined;
    const firstPending = new Promise<void>((resolve) => {
      releaseFirst = resolve;
    });
    let finish: (() => void) | undefined;
    const finished = new Promise<void>((resolve) => {
      finish = resolve;
    });
    const drafts: string[] = [];
    const handle = vi.fn(async (isbn: string) => {
      if (isbn === "9780140449143") await firstPending;
      drafts.push(isbn);
      if (drafts.length === 2) finish?.();
    });
    const queue = createIsbnDetectionQueue();

    expect(queue.enqueue("9780140449143", handle)).toBe("queued");
    expect(queue.enqueue("9780140446364", handle)).toBe("queued");
    expect(queue.enqueue("9780140446364", handle)).toBe("duplicate");
    expect(drafts).toEqual([]);

    releaseFirst?.();
    await finished;
    expect(drafts).toEqual(["9780140449143", "9780140446364"]);
    expect(handle).toHaveBeenCalledTimes(2);
  });

  it("reports overflow instead of silently dropping beyond its bound", () => {
    const queue = createIsbnDetectionQueue(2);
    const neverCompletes = () => new Promise<void>(() => undefined);

    expect(queue.enqueue("9780140449143", neverCompletes)).toBe("queued");
    expect(queue.enqueue("9780140446364", neverCompletes)).toBe("queued");
    expect(queue.enqueue("9780261103573", neverCompletes)).toBe("full");
  });

  it("continues with the next detection when one handler rejects", async () => {
    let finish: (() => void) | undefined;
    const finished = new Promise<void>((resolve) => {
      finish = resolve;
    });
    const handled: string[] = [];
    const failure = vi.fn();
    const queue = createIsbnDetectionQueue(50, failure);
    const handle = (isbn: string): Promise<void> => {
      if (isbn === "9780140449143") {
        return Promise.reject(new Error("lookup failed"));
      }
      handled.push(isbn);
      finish?.();
      return Promise.resolve();
    };

    queue.enqueue("9780140449143", handle);
    queue.enqueue("9780140446364", handle);
    await finished;

    expect(failure).toHaveBeenCalledOnce();
    expect(handled).toEqual(["9780140446364"]);
  });
});
