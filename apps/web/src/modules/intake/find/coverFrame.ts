// What part of the camera picture lies under the frame shown on top of it.
export interface Box {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

/** Maps a frame drawn over a video that fills its box (`object-fit: cover`). */
export function sourceUnderFrame(
  video: Readonly<{ width: number; height: number }>,
  shown: Box,
  frame: Box,
): Box {
  const scale = Math.max(
    shown.width / video.width,
    shown.height / video.height,
  );
  const hiddenX = (video.width * scale - shown.width) / 2;
  const hiddenY = (video.height * scale - shown.height) / 2;
  const x = Math.max(0, (frame.x - shown.x + hiddenX) / scale);
  const y = Math.max(0, (frame.y - shown.y + hiddenY) / scale);
  return {
    x,
    y,
    width: Math.min(frame.width / scale, video.width - x),
    height: Math.min(frame.height / scale, video.height - y),
  };
}

const COVER_WIDTH = 1000;
const COVER_HEIGHT = 1500;

export function photographFrame(
  video: HTMLVideoElement,
  frame: Element,
): Promise<Blob> {
  const source = sourceUnderFrame(
    { width: video.videoWidth, height: video.videoHeight },
    video.getBoundingClientRect(),
    frame.getBoundingClientRect(),
  );
  const canvas = document.createElement("canvas");
  canvas.width = COVER_WIDTH;
  canvas.height = COVER_HEIGHT;
  const context = canvas.getContext("2d", { alpha: false });
  if (context === null) return Promise.reject(new Error("No canvas."));
  context.imageSmoothingQuality = "high";
  context.drawImage(
    video,
    source.x,
    source.y,
    source.width,
    source.height,
    0,
    0,
    COVER_WIDTH,
    COVER_HEIGHT,
  );
  return new Promise((resolve, reject) => {
    canvas.toBlob(
      (blob) => {
        if (blob === null) reject(new Error("The photo could not be saved."));
        else resolve(blob);
      },
      "image/jpeg",
      0.9,
    );
  });
}
