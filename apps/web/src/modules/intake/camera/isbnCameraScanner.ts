import { isNativeAndroidApp } from "../../../shared/platform/runtimePlatform";

export const DEFAULT_DUPLICATE_WINDOW_MS = 1_500;

export type IsbnCameraStartResult =
  | {
      readonly kind: "started";
      readonly previewMode?: "native" | "web";
      readonly stop: () => void;
    }
  | { readonly kind: "unsupported" | "permission-denied" | "unavailable" };

export interface IsbnBarcodeScanner {
  start(options: IsbnCameraStartOptions): Promise<IsbnCameraStartResult>;
}

type DecodeControls = Readonly<{ stop: () => void }>;

export interface CameraDecoder {
  decode(
    constraints: MediaStreamConstraints,
    preview: HTMLVideoElement,
    onValue: (value: string) => void,
  ): Promise<DecodeControls>;
}

export interface IsbnCameraScannerOptions {
  readonly loadDecoder?: () => Promise<CameraDecoder>;
  readonly isSupported?: () => boolean;
  readonly isPortrait?: () => boolean;
  readonly now?: () => number;
  readonly duplicateWindowMs?: number;
  readonly isNativeAndroid?: () => boolean;
  readonly loadNativeScanner?: () => Promise<IsbnBarcodeScanner>;
}

export interface IsbnCameraStartOptions {
  readonly preview: HTMLVideoElement;
  readonly onDetected: (isbn: string) => void;
  readonly onError?: (kind: "permission-denied" | "unavailable") => void;
  readonly signal?: AbortSignal;
}

export function createIsbnCameraScanner(
  options: IsbnCameraScannerOptions = {},
) {
  const loadDecoder = options.loadDecoder ?? loadZxingDecoder;
  const isSupported = options.isSupported ?? supportsCamera;
  const isPortrait = options.isPortrait ?? isPortraitViewport;
  const now = options.now ?? Date.now;
  const duplicateWindowMs =
    options.duplicateWindowMs ?? DEFAULT_DUPLICATE_WINDOW_MS;
  const isNativeAndroid = options.isNativeAndroid ?? isNativeAndroidApp;
  const loadNativeScanner =
    options.loadNativeScanner ??
    (() =>
      import("./nativeIsbnBarcodeScanner").then(
        ({ createNativeIsbnBarcodeScanner }) =>
          createNativeIsbnBarcodeScanner({ duplicateWindowMs, now }),
      ));

  return {
    async start({
      preview,
      onDetected,
      onError,
      signal,
    }: IsbnCameraStartOptions): Promise<IsbnCameraStartResult> {
      if (isNativeAndroid()) {
        const scanner = await loadNativeScanner();
        return scanner.start({
          preview,
          onDetected,
          ...(onError === undefined ? {} : { onError }),
          ...(signal === undefined ? {} : { signal }),
        });
      }
      if (!isSupported()) return { kind: "unsupported" };
      if (isAborted(signal)) return { kind: "unavailable" };

      let controls: DecodeControls | null = null;
      let stopped = false;
      let previousIsbn: string | null = null;
      let previousDetectionAt = Number.NEGATIVE_INFINITY;

      const stop = () => {
        if (stopped) return;
        stopped = true;
        signal?.removeEventListener("abort", stop);
        controls?.stop();
        stopPreviewTracks(preview);
      };

      try {
        const decoder = await loadDecoder();
        if (isAborted(signal)) {
          stop();
          return { kind: "unavailable" };
        }
        const portrait = isPortrait();
        controls = await decoder.decode(
          {
            audio: false,
            video: {
              facingMode: { ideal: "environment" },
              height: { ideal: portrait ? 1920 : 1080 },
              width: { ideal: portrait ? 1080 : 1920 },
            },
          },
          preview,
          (value) => {
            if (stopped) return;
            const isbn = canonicalIsbn13(value);
            if (isbn === null) return;
            const detectedAt = now();
            if (
              isbn === previousIsbn &&
              detectedAt - previousDetectionAt < duplicateWindowMs
            ) {
              return;
            }
            previousIsbn = isbn;
            previousDetectionAt = detectedAt;
            onDetected(isbn);
          },
        );
        await preferContinuousFocus(preview);
        if (isAborted(signal)) {
          stop();
          return { kind: "unavailable" };
        }
        signal?.addEventListener("abort", stop, { once: true });
        return { kind: "started", stop };
      } catch (error) {
        stop();
        return {
          kind: isPermissionDenied(error) ? "permission-denied" : "unavailable",
        };
      }
    },
  };
}

async function preferContinuousFocus(preview: HTMLVideoElement): Promise<void> {
  const stream: unknown = preview.srcObject;
  if (!hasVideoTracks(stream)) return;
  const track: MediaStreamTrack | undefined = stream.getVideoTracks()[0];
  if (track === undefined || typeof track.getCapabilities !== "function")
    return;
  const capabilities: unknown = track.getCapabilities();
  if (typeof capabilities !== "object" || capabilities === null) return;
  const focusModes: unknown = Reflect.get(capabilities, "focusMode");
  if (!Array.isArray(focusModes) || !focusModes.includes("continuous")) return;
  const continuousFocus = {
    focusMode: "continuous",
  } as unknown as MediaTrackConstraintSet;
  try {
    await track.applyConstraints({ advanced: [continuousFocus] });
  } catch {
    // Camera capability reports are not reliable on every Android device.
    // Scanning remains usable with the browser's default focus behavior.
  }
}

function hasVideoTracks(
  value: unknown,
): value is Readonly<{ getVideoTracks: () => MediaStreamTrack[] }> {
  return (
    typeof value === "object" &&
    value !== null &&
    "getVideoTracks" in value &&
    typeof value.getVideoTracks === "function"
  );
}

export function canonicalIsbn13(value: string): string | null {
  const digits = value.replace(/[\s-]/gu, "");
  if (!/^(?:978|979)[0-9]{10}$/u.test(digits)) return null;
  let sum = 0;
  for (let index = 0; index < 12; index += 1) {
    sum += Number(digits[index]) * (index % 2 === 0 ? 1 : 3);
  }
  const checkDigit = (10 - (sum % 10)) % 10;
  return checkDigit === Number(digits[12]) ? digits : null;
}

async function loadZxingDecoder(): Promise<CameraDecoder> {
  const { BarcodeFormat, BrowserMultiFormatReader } =
    await import("@zxing/browser");
  const reader = new BrowserMultiFormatReader();
  reader.possibleFormats = [BarcodeFormat.EAN_13];
  return {
    async decode(constraints, preview, onValue) {
      const controls = await reader.decodeFromConstraints(
        constraints,
        preview,
        (result) => {
          if (result !== undefined) onValue(result.getText());
        },
      );
      return {
        stop: () => {
          controls.stop();
        },
      };
    },
  };
}

function supportsCamera(): boolean {
  if (typeof navigator === "undefined") return false;
  const mediaDevices: unknown = Reflect.get(navigator, "mediaDevices");
  return (
    typeof mediaDevices === "object" &&
    mediaDevices !== null &&
    "getUserMedia" in mediaDevices &&
    typeof mediaDevices.getUserMedia === "function"
  );
}

function isPortraitViewport(): boolean {
  if (typeof window === "undefined") return false;
  if (typeof window.matchMedia === "function") {
    return window.matchMedia("(orientation: portrait)").matches;
  }
  return window.innerHeight > window.innerWidth;
}

function isAborted(signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true;
}

function stopPreviewTracks(preview: HTMLVideoElement): void {
  const stream = preview.srcObject as MediaStream | null;
  if (stream !== null && typeof stream.getTracks === "function") {
    for (const track of stream.getTracks()) track.stop();
  }
  preview.srcObject = null;
}

function isPermissionDenied(error: unknown): boolean {
  if (typeof error !== "object" || error === null || !("name" in error)) {
    return false;
  }
  return (
    error.name === "NotAllowedError" || error.name === "PermissionDeniedError"
  );
}
