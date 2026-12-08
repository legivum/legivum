import { describe, expect, it, vi } from "vitest";

import { registerPwaServiceWorker } from "./registerServiceWorker";

describe("PWA service worker registration", () => {
  it("registers the generated worker only in production", async () => {
    const update = vi.fn().mockResolvedValue(undefined);
    const register = vi.fn().mockResolvedValue({ update });

    await registerPwaServiceWorker({
      production: true,
      native: false,
      serviceWorker: { register, getRegistrations: vi.fn() },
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
      native: false,
      serviceWorker: { register, getRegistrations: vi.fn() },
    });
    await registerPwaServiceWorker({
      production: true,
      native: false,
      serviceWorker: undefined,
    });

    expect(register).not.toHaveBeenCalled();
  });

  it("removes an old worker and its caches in the Android app", async () => {
    const register = vi.fn();
    const unregister = vi.fn().mockResolvedValue(true);
    const deleted: string[] = [];

    await registerPwaServiceWorker({
      production: true,
      native: true,
      serviceWorker: {
        register,
        getRegistrations: vi.fn().mockResolvedValue([{ unregister }]),
      },
      caches: {
        keys: vi
          .fn()
          .mockResolvedValue([
            "workbox-precache-v2-https://localhost/",
            "legivum-ocr-runtime-v1",
            "someone-else",
          ]),
        delete: vi.fn((name: string) => {
          deleted.push(name);
          return Promise.resolve(true);
        }),
      },
    });

    expect(register).not.toHaveBeenCalled();
    expect(unregister).toHaveBeenCalledOnce();
    expect(deleted).toEqual([
      "workbox-precache-v2-https://localhost/",
      "legivum-ocr-runtime-v1",
    ]);
  });
});
