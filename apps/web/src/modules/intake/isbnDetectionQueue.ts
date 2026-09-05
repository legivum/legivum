export const ISBN_DETECTION_QUEUE_LIMIT = 50;

type DetectionHandler = (isbn: string) => Promise<void>;

export type DetectionEnqueueResult = "queued" | "duplicate" | "full";

export interface IsbnDetectionQueue {
  enqueue(isbn: string, handle: DetectionHandler): DetectionEnqueueResult;
}

export function createIsbnDetectionQueue(
  capacity = ISBN_DETECTION_QUEUE_LIMIT,
  onFailure: () => void = () => undefined,
): IsbnDetectionQueue {
  const pending: {
    readonly isbn: string;
    readonly handle: DetectionHandler;
  }[] = [];
  const accepted = new Set<string>();
  let processing = false;

  const drain = async () => {
    if (processing) return;
    processing = true;
    try {
      let next = pending.shift();
      while (next !== undefined) {
        try {
          await next.handle(next.isbn);
        } catch {
          onFailure();
        } finally {
          accepted.delete(next.isbn);
        }
        next = pending.shift();
      }
    } finally {
      processing = false;
      if (pending.length > 0) void drain();
    }
  };

  return {
    enqueue(isbn, handle) {
      if (accepted.has(isbn)) return "duplicate";
      if (accepted.size >= capacity) return "full";
      accepted.add(isbn);
      pending.push({ isbn, handle });
      void drain();
      return "queued";
    },
  };
}
