import type { PluginListenerHandle } from "@capacitor/core";

import {
  canonicalIsbn13,
  DEFAULT_DUPLICATE_WINDOW_MS,
  type IsbnBarcodeScanner,
} from "./isbnCameraScanner";

type PermissionState =
  "denied" | "granted" | "limited" | "prompt" | "prompt-with-rationale";

type NativeBarcode = Readonly<{
  displayValue: string;
  rawValue?: string;
}>;

export interface NativeBarcodePluginAdapter {
  isSupported(): Promise<Readonly<{ supported: boolean }>>;
  checkPermissions(): Promise<Readonly<{ camera: PermissionState }>>;
  requestPermissions(): Promise<Readonly<{ camera: PermissionState }>>;
  addListener(
    eventName: "barcodesScanned",
    listener: (event: Readonly<{ barcodes: NativeBarcode[] }>) => void,
  ): Promise<PluginListenerHandle>;
  addListener(
    eventName: "scanError",
    listener: () => void,
  ): Promise<PluginListenerHandle>;
  startScan(
    options: Readonly<{
      formats: readonly unknown[];
      lensFacing: unknown;
      resolution: unknown;
    }>,
  ): Promise<void>;
  stopScan(): Promise<void>;
}

export interface NativeBarcodeModuleAdapter {
  readonly BarcodeFormat: Readonly<{ Ean13: unknown }>;
  readonly BarcodeScanner: NativeBarcodePluginAdapter;
  readonly LensFacing: Readonly<{ Back: unknown }>;
  readonly Resolution: Readonly<{ "1920x1080": unknown }>;
}

export type NativeIsbnBarcodeScannerOptions = Readonly<{
  activeClassTarget?: Pick<DOMTokenList, "add" | "remove">;
  duplicateWindowMs?: number;
  loadPlugin?: () => Promise<NativeBarcodeModuleAdapter>;
  now?: () => number;
}>;

const ACTIVE_CLASS = "native-barcode-scanner-active";

export function createNativeIsbnBarcodeScanner(
  options: NativeIsbnBarcodeScannerOptions = {},
): IsbnBarcodeScanner {
  const duplicateWindowMs =
    options.duplicateWindowMs ?? DEFAULT_DUPLICATE_WINDOW_MS;
  const loadPlugin =
    options.loadPlugin ??
    (() =>
      import("@capacitor-mlkit/barcode-scanning") as Promise<NativeBarcodeModuleAdapter>);
  const now = options.now ?? Date.now;
  const activeClassTarget =
    options.activeClassTarget ?? nativeScannerClassTarget();

  return {
    async start({ onDetected, onError, signal }) {
      if (isSignalAborted(signal)) return { kind: "unavailable" };

      let plugin: NativeBarcodePluginAdapter | null = null;
      const listeners: PluginListenerHandle[] = [];
      let stopped = false;
      let scanStarted = false;
      let previousIsbn: string | null = null;
      let previousDetectionAt = Number.NEGATIVE_INFINITY;

      const cleanup = async () => {
        if (stopped) return;
        stopped = true;
        signal?.removeEventListener("abort", stop);
        activeClassTarget.remove(ACTIVE_CLASS);
        await Promise.allSettled(
          listeners.map((listener) => listener.remove()),
        );
        if (scanStarted && plugin !== null) {
          await plugin.stopScan().catch(() => undefined);
        }
      };
      const stop = () => {
        void cleanup();
      };

      try {
        const nativeModule = await loadPlugin();
        plugin = nativeModule.BarcodeScanner;
        const support = await plugin.isSupported();
        if (!support.supported) return { kind: "unsupported" };

        let permission = await plugin.checkPermissions();
        if (
          permission.camera !== "granted" &&
          permission.camera !== "limited"
        ) {
          permission = await plugin.requestPermissions();
        }
        if (
          permission.camera !== "granted" &&
          permission.camera !== "limited"
        ) {
          return { kind: "permission-denied" };
        }
        if (isSignalAborted(signal)) return { kind: "unavailable" };

        listeners.push(
          await plugin.addListener("barcodesScanned", ({ barcodes }) => {
            for (const barcode of barcodes) {
              const isbn = canonicalIsbn13(
                barcode.rawValue ?? barcode.displayValue,
              );
              if (isbn === null) continue;
              const detectedAt = now();
              if (
                isbn === previousIsbn &&
                detectedAt - previousDetectionAt < duplicateWindowMs
              ) {
                continue;
              }
              previousIsbn = isbn;
              previousDetectionAt = detectedAt;
              onDetected(isbn);
            }
          }),
        );
        listeners.push(
          await plugin.addListener("scanError", () => {
            onError?.("unavailable");
            void cleanup();
          }),
        );

        activeClassTarget.add(ACTIVE_CLASS);
        scanStarted = true;
        await plugin.startScan({
          formats: [nativeModule.BarcodeFormat.Ean13],
          lensFacing: nativeModule.LensFacing.Back,
          resolution: nativeModule.Resolution["1920x1080"],
        });
        if (isSignalAborted(signal)) {
          await cleanup();
          return { kind: "unavailable" };
        }
        signal?.addEventListener("abort", stop, { once: true });
        return { kind: "started", previewMode: "native", stop };
      } catch {
        await cleanup();
        return { kind: "unavailable" };
      }
    },
  };
}

function isSignalAborted(signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true;
}

function nativeScannerClassTarget(): Pick<DOMTokenList, "add" | "remove"> {
  return {
    add: (token) => {
      document.documentElement.classList.add(token);
      document.body.classList.add(token);
    },
    remove: (token) => {
      document.documentElement.classList.remove(token);
      document.body.classList.remove(token);
    },
  };
}
