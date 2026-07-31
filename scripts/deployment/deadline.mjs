import { DeploymentContractError } from "./contract.mjs";

// A shared time budget for the deployment smoke. One `Deadline` is threaded
// through a sequence of I/O calls (docker/compose/inspect, HTTP probes) so no
// single call — and no action-plus-wait pair — can outlast the budget it
// belongs to. The clock is injectable so tests need no real time.
export class Deadline {
  #expiresAt;
  #now;

  constructor(expiresAt, now) {
    this.#expiresAt = expiresAt;
    this.#now = now;
  }

  static after(budgetMs, { now = Date.now } = {}) {
    if (!Number.isSafeInteger(budgetMs) || budgetMs <= 0) {
      throw new DeploymentContractError(
        "A positive deadline budget is required.",
      );
    }
    if (typeof now !== "function") {
      throw new DeploymentContractError("A deadline clock must be a function.");
    }
    return new Deadline(now() + budgetMs, now);
  }

  remaining() {
    return this.#expiresAt - this.#now();
  }

  expired() {
    return this.remaining() <= 0;
  }

  // Clamps a per-call cap down to the budget still left, so a single I/O call
  // cannot outlive the shared deadline. Throws once the budget is spent.
  timeoutFor(capMs) {
    if (!Number.isSafeInteger(capMs) || capMs <= 0) {
      throw new DeploymentContractError(
        "A positive per-call timeout cap is required.",
      );
    }
    const remaining = this.remaining();
    if (remaining <= 0) {
      throw new DeploymentContractError(
        "The operation deadline has already elapsed.",
      );
    }
    return Math.max(1, Math.min(capMs, remaining));
  }
}

// Runs a multi-stage operation under one shared deadline. The callback must
// thread the supplied Deadline through every I/O call and poll. Rechecking at
// the boundary rejects a final stage that reports success only after consuming
// the aggregate budget.
export async function runWithinDeadline(
  budgetMs,
  operation,
  { now = Date.now } = {},
) {
  if (typeof operation !== "function") {
    throw new DeploymentContractError(
      "A deadline-bound operation must be a function.",
    );
  }
  const deadline = Deadline.after(budgetMs, { now });
  const value = await operation(deadline);
  if (deadline.expired()) {
    throw new DeploymentContractError("The operation deadline elapsed.");
  }
  return value;
}

// Polls `attempt` until it reports done or the deadline elapses. The deadline
// is rechecked AFTER each attempt's I/O (which may itself have consumed the
// budget) before sleeping, so the loop never sleeps past its own deadline. The
// sleep is injectable so tests advance a fake clock instead of waiting.
export async function pollWithDeadline({
  deadline,
  intervalMs,
  sleep,
  attempt,
  onTimeout,
}) {
  if (!(deadline instanceof Deadline)) {
    throw new DeploymentContractError("A Deadline is required to poll.");
  }
  if (typeof attempt !== "function" || typeof sleep !== "function") {
    throw new DeploymentContractError(
      "Polling requires attempt and sleep functions.",
    );
  }
  if (!Number.isSafeInteger(intervalMs) || intervalMs <= 0) {
    throw new DeploymentContractError(
      "A positive poll interval is required.",
    );
  }

  while (!deadline.expired()) {
    const outcome = await attempt(deadline);
    // Recheck expiry AFTER the attempt's I/O and BEFORE accepting a done
    // result: an attempt whose I/O overran the budget is a timeout, not a late
    // success (which would return with remaining < 0).
    if (deadline.expired()) {
      break;
    }
    if (outcome && outcome.done) {
      return outcome.value;
    }
    await sleep(Math.min(intervalMs, Math.max(1, deadline.remaining())));
  }

  throw typeof onTimeout === "function"
    ? onTimeout()
    : new DeploymentContractError("The operation deadline elapsed.");
}

// Performs a single `fetch` bounded by an abort signal so a hung request can
// never block past its timeout. Both the fetch implementation and the signal
// factory are injectable; production uses the platform `fetch` and
// `AbortSignal.timeout`.
export function fetchWithTimeout(
  url,
  {
    method = "GET",
    timeoutMs,
    fetchImpl = fetch,
    createSignal = (ms) => AbortSignal.timeout(ms),
  } = {},
) {
  if (!Number.isSafeInteger(timeoutMs) || timeoutMs <= 0) {
    return Promise.reject(
      new DeploymentContractError("A positive fetch timeout is required."),
    );
  }
  const signal = createSignal(timeoutMs);
  return fetchImpl(url, { method, signal });
}
