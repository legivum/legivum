import { afterEach, expect, it } from "vitest";

import { anySignal } from "./anySignal";

const any = Object.getOwnPropertyDescriptor(AbortSignal, "any");
afterEach(() => {
  if (any !== undefined) Object.defineProperty(AbortSignal, "any", any);
});

it.each([
  ["where the browser can", () => undefined],
  [
    "where the web view is older",
    () => Reflect.deleteProperty(AbortSignal, "any"),
  ],
])("stops with the first signal that stops, %s", (_name, prepare) => {
  prepare();
  const first = new AbortController();
  const second = new AbortController();
  const either = anySignal([first.signal, second.signal]);
  expect(either.aborted).toBe(false);
  second.abort("enough");
  expect(either.aborted).toBe(true);
  expect(either.reason).toBe("enough");
  first.abort("too late");
  expect(either.reason).toBe("enough");
  expect(anySignal([AbortSignal.abort("before")]).reason).toBe("before");
});
