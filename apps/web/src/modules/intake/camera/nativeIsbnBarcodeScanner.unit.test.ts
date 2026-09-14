import { describe, expect, it, vi } from "vitest";

import {
  createNativeIsbnBarcodeScanner,
  type NativeBarcodeModuleAdapter,
  type NativeBarcodePluginAdapter,
} from "./nativeIsbnBarcodeScanner";

describe("native ISBN barcode scanner", () => {
  it("reports unsupported hardware without requesting permission", async () => {
    const fixture = nativeFixture({ supported: false });
    const result = await fixture.scanner.start(startOptions());

    expect(result.kind).toBe("unsupported");
    expect(fixture.plugin.requestPermissions).not.toHaveBeenCalled();
    expect(fixture.plugin.startScan).not.toHaveBeenCalled();
  });

  it("reports a denied camera permission and does not start capture", async () => {
    const fixture = nativeFixture({
      checkedPermission: "prompt",
      requestedPermission: "denied",
    });
    const result = await fixture.scanner.start(startOptions());

    expect(result.kind).toBe("permission-denied");
    expect(fixture.plugin.requestPermissions).toHaveBeenCalledOnce();
    expect(fixture.plugin.startScan).not.toHaveBeenCalled();
  });

  it("emits only canonical ISBN-13 values and cleans up idempotently", async () => {
    let currentTime = 1_000;
    const detected = vi.fn();
    const fixture = nativeFixture({ now: () => currentTime });
    const result = await fixture.scanner.start(
      startOptions({ onDetected: detected }),
    );

    expect(result).toMatchObject({ kind: "started", previewMode: "native" });
    expect(fixture.activeClassTarget.add).toHaveBeenCalledWith(
      "native-barcode-scanner-active",
    );
    expect(fixture.plugin.startScan).toHaveBeenCalledWith({
      formats: ["EAN_13"],
      lensFacing: "BACK",
      resolution: "1920x1080",
    });

    fixture.emitBarcodes("4006381333931", "978-0-14-044914-3");
    fixture.emitBarcodes("9780140449143");
    currentTime += 1_500;
    fixture.emitBarcodes("9780140449143");
    expect(detected.mock.calls).toEqual([["9780140449143"], ["9780140449143"]]);

    if (result.kind !== "started") return;
    result.stop();
    result.stop();
    await vi.waitFor(() => {
      expect(fixture.plugin.stopScan).toHaveBeenCalledOnce();
    });
    expect(fixture.removeListeners).toHaveBeenCalledTimes(2);
    expect(fixture.activeClassTarget.remove).toHaveBeenCalledOnce();
  });

  it("surfaces a runtime camera failure and releases native capture", async () => {
    const onError = vi.fn();
    const fixture = nativeFixture();
    const result = await fixture.scanner.start(startOptions({ onError }));
    expect(result.kind).toBe("started");

    fixture.emitScanError();
    await vi.waitFor(() => {
      expect(onError).toHaveBeenCalledWith("unavailable");
      expect(fixture.plugin.stopScan).toHaveBeenCalledOnce();
    });
  });
});

type PermissionState =
  "denied" | "granted" | "limited" | "prompt" | "prompt-with-rationale";

function nativeFixture(
  options: Readonly<{
    checkedPermission?: PermissionState;
    now?: () => number;
    requestedPermission?: PermissionState;
    supported?: boolean;
  }> = {},
) {
  let barcodeListener:
    | ((event: {
        barcodes: { displayValue: string; rawValue?: string }[];
      }) => void)
    | null = null;
  let errorListener: (() => void) | null = null;
  const removeListeners = vi.fn(() => Promise.resolve());
  const addListener = vi.fn((eventName: string, listener: unknown) => {
    if (eventName === "barcodesScanned") {
      barcodeListener = listener as typeof barcodeListener;
    } else {
      errorListener = listener as typeof errorListener;
    }
    return Promise.resolve({ remove: removeListeners });
  }) as unknown as NativeBarcodePluginAdapter["addListener"];
  const plugin = {
    addListener,
    checkPermissions: vi.fn(() =>
      Promise.resolve({ camera: options.checkedPermission ?? "granted" }),
    ),
    isSupported: vi.fn(() =>
      Promise.resolve({ supported: options.supported ?? true }),
    ),
    requestPermissions: vi.fn(() =>
      Promise.resolve({ camera: options.requestedPermission ?? "granted" }),
    ),
    startScan: vi.fn(() => Promise.resolve()),
    stopScan: vi.fn(() => Promise.resolve()),
  } satisfies NativeBarcodePluginAdapter;
  const module = {
    BarcodeFormat: { Ean13: "EAN_13" },
    BarcodeScanner: plugin,
    LensFacing: { Back: "BACK" },
    Resolution: { "1920x1080": "1920x1080" },
  } satisfies NativeBarcodeModuleAdapter;
  const activeClassTarget = {
    add: vi.fn(),
    remove: vi.fn(),
  };
  const scanner = createNativeIsbnBarcodeScanner({
    activeClassTarget,
    loadPlugin: () => Promise.resolve(module),
    ...(options.now === undefined ? {} : { now: options.now }),
  });
  return {
    activeClassTarget,
    emitBarcodes: (...values: string[]) => {
      barcodeListener?.({
        barcodes: values.map((rawValue) => ({
          displayValue: rawValue,
          rawValue,
        })),
      });
    },
    emitScanError: () => {
      errorListener?.();
    },
    plugin,
    removeListeners,
    scanner,
  };
}

function startOptions(
  overrides: Readonly<{
    onDetected?: (isbn: string) => void;
    onError?: (kind: "permission-denied" | "unavailable") => void;
  }> = {},
) {
  return {
    onDetected: overrides.onDetected ?? vi.fn(),
    preview: {} as HTMLVideoElement,
    ...(overrides.onError === undefined ? {} : { onError: overrides.onError }),
  };
}
