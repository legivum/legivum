import { act, cleanup, render, screen } from "@testing-library/react";
import { useRef } from "react";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { useLibraryDensity } from "./useLibraryDensity";

function List() {
  const list = useRef<HTMLDivElement>(null);
  const { inRow } = useLibraryDensity(list);
  return (
    <div ref={list} data-testid="list">
      {inRow}
    </div>
  );
}

function native(platform: "android" | "web") {
  vi.stubGlobal("Capacitor", { getPlatform: () => platform });
}

/** Two fingers this far apart; whether the page may still zoom. */
function fingers(type: string, apart: number): boolean {
  const target = screen.getByTestId("list");
  const touches = [100, 100 + apart].map(
    (clientX, identifier) =>
      new Touch({ identifier, target, clientX, clientY: 50 }),
  );
  let allowed = true;
  act(() => {
    allowed = target.dispatchEvent(
      new TouchEvent(type, { touches, bubbles: true, cancelable: true }),
    );
  });
  return allowed;
}

beforeEach(() => {
  window.localStorage.clear();
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

it("fits more books in a row when two fingers close, and fewer when they open", () => {
  native("android");
  render(<List />);
  const list = screen.getByTestId("list");
  expect(list).toHaveTextContent("3");
  fingers("touchstart", 200);
  expect(fingers("touchmove", 190)).toBe(false);
  expect(list).toHaveTextContent("3");
  fingers("touchmove", 140);
  expect(list).toHaveTextContent("4");
  for (const apart of [100, 70, 50, 35]) fingers("touchmove", apart);
  expect(list).toHaveTextContent("5");
  fingers("touchmove", 60);
  expect(list).toHaveTextContent("4");
  cleanup();
  render(<List />);
  expect(screen.getByTestId("list")).toHaveTextContent("4");
});

it("leaves the zoom of a browser alone", () => {
  native("web");
  render(<List />);
  fingers("touchstart", 200);
  expect(fingers("touchmove", 100)).toBe(true);
  expect(screen.getByTestId("list")).toHaveTextContent("3");
});
