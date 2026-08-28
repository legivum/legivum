import { describe, expect, it, vi } from "vitest";

import { registerPwaServiceWorker } from "./registerServiceWorker";

describe("PWA service worker registration", () => {
  it("registers the generated worker only in production", async () => {
    const update = vi.fn().mockResolvedValue(undefined);
    const register = vi.fn().mockResolvedValue({ update });

    await registerPwaServiceWorker({
      production: true,
      serviceWorker: { register },
    });

    expect(register).toHaveBeenCalledExactlyOnceWith("/sw.js", {
      scope: "/",
      updateViaCache: "none",
    });
    expect(update).toHaveBeenCalledOnce();
  });

  it("does not register in development or unsupported browsers", async () => {
    const register = vi.fn().mockResolvedValue({
      update: vi.fn().mockResolvedValue(undefined),
    });

    await registerPwaServiceWorker({
      production: false,
      serviceWorker: { register },
    });
    await registerPwaServiceWorker({
      production: true,
      serviceWorker: undefined,
    });

    expect(register).not.toHaveBeenCalled();
  });
});
