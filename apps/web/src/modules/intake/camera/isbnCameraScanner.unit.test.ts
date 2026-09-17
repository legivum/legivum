import { describe, expect, it, vi } from "vitest";

import {
  canonicalIsbn13,
  createIsbnCameraScanner,
  type CameraDecoder,
} from "./isbnCameraScanner";

describe("ISBN camera scanner", () => {
  it("selects the native capability without loading the web decoder", async () => {
    const start = vi.fn(() =>
      Promise.resolve({
        kind: "started" as const,
        previewMode: "native" as const,
        stop: vi.fn(),
      }),
    );
    const loadDecoder = vi.fn<() => Promise<CameraDecoder>>();
    const result = await createIsbnCameraScanner({
      isNativeAndroid: () => true,
      loadDecoder,
      loadNativeScanner: () => Promise.resolve({ start }),
    }).start({ preview: preview(), onDetected: vi.fn() });

    expect(result).toMatchObject({ kind: "started", previewMode: "native" });
    expect(start).toHaveBeenCalledOnce();
    expect(loadDecoder).not.toHaveBeenCalled();
  });

  it("does not load the decoder when camera capture is unsupported", async () => {
    const loadDecoder = vi.fn<() => Promise<CameraDecoder>>();
    const result = await createIsbnCameraScanner({
      isSupported: () => false,
      loadDecoder,
    }).start({ preview: preview(), onDetected: vi.fn() });

    expect(result.kind).toBe("unsupported");
    expect(loadDecoder).not.toHaveBeenCalled();
  });

  it("accepts valid book EAN values and debounces consecutive frames", async () => {
    let emit: ((value: string) => void) | undefined;
    let currentTime = 1_000;
    const detected = vi.fn();
    const applyConstraints = vi.fn(() => Promise.resolve());
    const stream = {
      getVideoTracks: () => [
        {
          applyConstraints,
          getCapabilities: () => ({ focusMode: ["manual", "continuous"] }),
        },
      ],
    };
    const video = preview();
    const decoder: CameraDecoder = {
      decode: (constraints, cameraPreview, onValue) => {
        expect(constraints).toEqual({
          audio: false,
          video: {
            facingMode: { ideal: "environment" },
            height: { ideal: 1080 },
            width: { ideal: 1920 },
          },
        });
        cameraPreview.srcObject = stream as unknown as MediaStream;
        emit = onValue;
        return Promise.resolve({ stop: vi.fn() });
      },
    };
    const result = await createIsbnCameraScanner({
      isSupported: () => true,
      isPortrait: () => false,
      loadDecoder: () => Promise.resolve(decoder),
      now: () => currentTime,
    }).start({ preview: video, onDetected: detected });

    expect(result.kind).toBe("started");
    expect(applyConstraints).toHaveBeenCalledWith({
      advanced: [{ focusMode: "continuous" }],
    });
    emit?.("4006381333931");
    emit?.("978-0-14-044914-3");
    emit?.("9780140449143");
    currentTime += 1_500;
    emit?.("9780140449143");
    expect(detected.mock.calls).toEqual([["9780140449143"], ["9780140449143"]]);
  });

  it("requests a high-resolution portrait stream on a portrait phone", async () => {
    const decode = vi.fn<CameraDecoder["decode"]>(() =>
      Promise.resolve({ stop: vi.fn() }),
    );

    const result = await createIsbnCameraScanner({
      isSupported: () => true,
      isPortrait: () => true,
      loadDecoder: () => Promise.resolve({ decode }),
    }).start({ preview: preview(), onDetected: vi.fn() });

    expect(result.kind).toBe("started");
    expect(decode.mock.calls[0]?.[0]).toEqual({
      audio: false,
      video: {
        facingMode: { ideal: "environment" },
        height: { ideal: 1920 },
        width: { ideal: 1080 },
      },
    });
  });

  it("returns permission-denied and releases preview tracks", async () => {
    const track = { stop: vi.fn() };
    const video = preview({ getTracks: () => [track] });
    const error = Object.assign(new Error("denied"), {
      name: "NotAllowedError",
    });
    const result = await createIsbnCameraScanner({
      isSupported: () => true,
      loadDecoder: () =>
        Promise.resolve({
          decode: () => Promise.reject(error),
        }),
    }).start({ preview: video, onDetected: vi.fn() });

    expect(result.kind).toBe("permission-denied");
    expect(track.stop).toHaveBeenCalledOnce();
    expect(video.srcObject).toBeNull();
  });

  it("stops decoder controls and every preview track idempotently", async () => {
    const controls = { stop: vi.fn() };
    const tracks = [{ stop: vi.fn() }, { stop: vi.fn() }];
    const video = preview({ getTracks: () => tracks });
    const result = await createIsbnCameraScanner({
      isSupported: () => true,
      loadDecoder: () =>
        Promise.resolve({ decode: () => Promise.resolve(controls) }),
    }).start({ preview: video, onDetected: vi.fn() });

    expect(result.kind).toBe("started");
    if (result.kind !== "started") return;
    result.stop();
    result.stop();
    expect(controls.stop).toHaveBeenCalledOnce();
    for (const track of tracks) expect(track.stop).toHaveBeenCalledOnce();
  });
});

describe("canonicalIsbn13", () => {
  it("requires an ISBN-13 book prefix and valid checksum", () => {
    expect(canonicalIsbn13("978-0-14-044914-3")).toBe("9780140449143");
    expect(canonicalIsbn13("9780140449142")).toBeNull();
    expect(canonicalIsbn13("4006381333931")).toBeNull();
  });
});

function preview(stream: unknown = null): HTMLVideoElement {
  return { srcObject: stream } as HTMLVideoElement;
}
