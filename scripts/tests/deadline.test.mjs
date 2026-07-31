import assert from "node:assert/strict";
import test from "node:test";

import { DeploymentContractError } from "../deployment/contract.mjs";
import {
  Deadline,
  fetchWithTimeout,
  pollWithDeadline,
  runWithinDeadline,
} from "../deployment/deadline.mjs";

test("a deadline clamps a per-call timeout to the shared remaining budget", () => {
  let now = 1000;
  const clock = () => now;
  const deadline = Deadline.after(30_000, { now: clock });

  // A generous per-call cap is clamped down to whatever budget is left, so no
  // single I/O call can outlast the deadline it belongs to.
  assert.equal(deadline.timeoutFor(60_000), 30_000);

  // A first action consumes part of the budget; the next draws from the same
  // shrinking remainder — the property the restart action+wait rely on.
  now = 1000 + 25_000;
  assert.equal(deadline.timeoutFor(60_000), 5_000);

  // A smaller cap wins when it is below the remaining budget.
  assert.equal(deadline.timeoutFor(2_000), 2_000);
});

test("a deadline reports expiry and refuses a timeout once elapsed", () => {
  let now = 0;
  const deadline = Deadline.after(10_000, { now: () => now });
  assert.equal(deadline.expired(), false);

  now = 10_000;
  assert.equal(deadline.expired(), true);
  assert.throws(() => deadline.timeoutFor(1_000), DeploymentContractError);
});

test("Deadline.after rejects a non-positive budget", () => {
  assert.throws(() => Deadline.after(0), DeploymentContractError);
  assert.throws(() => Deadline.after(-5), DeploymentContractError);
});

test("runWithinDeadline keeps one budget across every startup stage", async () => {
  let now = 0;
  const seenDeadlines = [];

  await assert.rejects(
    runWithinDeadline(
      100,
      async (deadline) => {
        seenDeadlines.push(deadline);
        deadline.timeoutFor(100);
        now += 40;

        seenDeadlines.push(deadline);
        deadline.timeoutFor(100);
        now += 40;

        seenDeadlines.push(deadline);
        deadline.timeoutFor(100);
        now += 21;
        return "late-startup-success";
      },
      { now: () => now },
    ),
    /operation deadline elapsed/,
  );

  assert.equal(seenDeadlines.length, 3);
  assert.ok(seenDeadlines.every((deadline) => deadline === seenDeadlines[0]));
});

test("pollWithDeadline rechecks the budget after each I/O before sleeping", async () => {
  let now = 0;
  const clock = () => now;
  const sleeps = [];
  // A fake sleep advances the fake clock instead of waiting in real time.
  const sleep = (ms) => {
    sleeps.push(ms);
    now += ms;
    return Promise.resolve();
  };
  const deadline = Deadline.after(100, { now: clock });

  let attempts = 0;
  const attempt = async () => {
    // Each attempt models an I/O call that itself consumes 60 units of budget.
    now += 60;
    attempts += 1;
    return { done: false };
  };

  await assert.rejects(
    pollWithDeadline({
      deadline,
      intervalMs: 10,
      sleep,
      attempt,
      onTimeout: () => new DeploymentContractError("poll timed out"),
    }),
    /poll timed out/,
  );

  // Iteration 1: not expired (t=0) → attempt (t=60) → recheck: 40 left → sleep
  // 10 (t=70). Iteration 2: not expired → attempt (t=130) → recheck AFTER the
  // I/O sees the budget gone and breaks WITHOUT sleeping past the deadline.
  assert.equal(attempts, 2);
  assert.deepEqual(sleeps, [10]);
});

test("pollWithDeadline rejects a done attempt whose I/O overran the deadline", async () => {
  let now = 0;
  const deadline = Deadline.after(100, { now: () => now });
  // The attempt reports success, but its I/O consumed more than the whole
  // budget: accepting it would be a late success (remaining < 0). It must be
  // treated as a timeout instead.
  const attempt = async () => {
    now += 150;
    return { done: true, value: "late" };
  };
  await assert.rejects(
    pollWithDeadline({
      deadline,
      intervalMs: 10,
      sleep: () => Promise.resolve(),
      attempt,
      onTimeout: () => new DeploymentContractError("overran"),
    }),
    /overran/,
  );
});

test("pollWithDeadline returns the attempt value as soon as it is done", async () => {
  let now = 0;
  const deadline = Deadline.after(1_000, { now: () => now });
  const value = await pollWithDeadline({
    deadline,
    intervalMs: 10,
    sleep: () => Promise.resolve(),
    attempt: async () => ({ done: true, value: "ready" }),
  });
  assert.equal(value, "ready");
});

test("fetchWithTimeout aborts a hanging fetch through an injected signal", async () => {
  const controller = new AbortController();
  const seenSignals = [];
  // A fetch that never settles unless its signal aborts models a hung request.
  const fetchImpl = (_url, options) => {
    seenSignals.push(options.signal);
    return new Promise((_resolve, reject) => {
      options.signal.addEventListener("abort", () => {
        reject(new Error("aborted-by-signal"));
      });
    });
  };

  const pending = fetchWithTimeout("http://127.0.0.1/health", {
    method: "GET",
    timeoutMs: 5_000,
    fetchImpl,
    createSignal: () => controller.signal,
  });
  // Simulate the timeout firing without waiting real milliseconds.
  controller.abort();

  await assert.rejects(pending, /aborted-by-signal/);
  assert.equal(seenSignals.length, 1);
  assert.equal(seenSignals[0], controller.signal);
});

test("fetchWithTimeout forwards method and resolves the underlying response", async () => {
  const calls = [];
  const fetchImpl = (url, options) => {
    calls.push({ url: String(url), method: options.method });
    return Promise.resolve({ status: 200 });
  };
  const response = await fetchWithTimeout("http://127.0.0.1/x", {
    method: "POST",
    timeoutMs: 1_000,
    fetchImpl,
    createSignal: () => new AbortController().signal,
  });
  assert.equal(response.status, 200);
  assert.deepEqual(calls, [{ url: "http://127.0.0.1/x", method: "POST" }]);
});

test("fetchWithTimeout requires a positive timeout", async () => {
  await assert.rejects(
    fetchWithTimeout("http://127.0.0.1/x", {
      timeoutMs: 0,
      fetchImpl: () => Promise.resolve({ status: 200 }),
    }),
    DeploymentContractError,
  );
});
