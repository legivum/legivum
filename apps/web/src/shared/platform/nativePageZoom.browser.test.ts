import { afterEach, describe, expect, it } from "vitest";

import { turnOffPageZoom } from "./nativePageZoom";

const added: Element[] = [];

afterEach(() => {
  document.documentElement.classList.remove("native-app");
  for (const element of added.splice(0)) element.remove();
});

describe("the page inside the Android app", () => {
  it("does not zoom and still reaches the screen's edges", () => {
    let viewport = document.querySelector('meta[name="viewport"]');
    const before = viewport?.getAttribute("content") ?? null;
    if (viewport === null) {
      viewport = document.createElement("meta");
      viewport.setAttribute("name", "viewport");
      document.head.append(viewport);
      added.push(viewport);
    }

    turnOffPageZoom();

    // Capacitor looks for these words to decide whether the page may do so.
    expect(viewport.getAttribute("content")).toContain("viewport-fit=cover");
    expect(viewport.getAttribute("content")).toContain("user-scalable=no");
    if (before !== null) viewport.setAttribute("content", before);
  });
});
