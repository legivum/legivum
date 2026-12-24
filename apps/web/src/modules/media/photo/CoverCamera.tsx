import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import { Dialog } from "../../../shared/ui/Dialog";
import { Icon } from "../../../shared/ui/Icon";
import type { BookSide } from "./corners";
import {
  flatPhoto,
  markCorners,
  type CornerPhoto,
  type FlatPhoto,
} from "./findCorners";
import { PhotoCorners } from "./PhotoCorners";

type CameraState = "starting" | "active" | "denied" | "unavailable";

// Takes the picture of a cover or a spine. A frame shows how to hold the book;
// its corners are then found in the photo, and the reader can move them.
export function CoverCamera({
  side = "front",
  onCapture,
  onClose,
}: Readonly<{
  side?: BookSide;
  /** `original`: the same picture without its light corrected, for reading. */
  onCapture: (photo: Blob, original: Blob) => void;
  onClose: () => void;
}>) {
  const { t } = useTranslation();
  const video = useRef<HTMLVideoElement>(null);
  const [state, setState] = useState<CameraState>("starting");
  const [picked, setPicked] = useState<CornerPhoto | null>(null);
  const [working, setWorking] = useState(false);
  const [failed, setFailed] = useState(false);
  const closed = useRef(false);
  useEffect(() => {
    closed.current = false;
    return () => {
      closed.current = true;
    };
  }, []);

  const live = picked === null && (state === "starting" || state === "active");
  const choosing = picked === null;

  useEffect(() => {
    if (!choosing) return;
    const closed = new AbortController();
    // Read through a call: it changes while the camera is starting.
    const isClosed = () => closed.signal.aborted;
    const stopWhenClosed = (stream: MediaStream) => {
      const stop = () => {
        for (const track of stream.getTracks()) track.stop();
      };
      if (closed.signal.aborted) stop();
      else closed.signal.addEventListener("abort", stop, { once: true });
    };
    void openCamera().then(
      async (stream) => {
        stopWhenClosed(stream);
        if (isClosed() || video.current === null) return;
        video.current.srcObject = stream;
        await video.current.play().catch(() => undefined);
        if (!isClosed()) setState("active");
      },
      (error: unknown) => {
        if (isClosed()) return;
        setState(
          error instanceof DOMException && error.name === "NotAllowedError"
            ? "denied"
            : "unavailable",
        );
      },
    );
    return () => {
      closed.abort();
    };
  }, [choosing]);

  const url = picked?.photo.url;
  useEffect(
    () => () => {
      if (url !== undefined) URL.revokeObjectURL(url);
    },
    [url],
  );

  const mark = async (source: Blob | HTMLVideoElement) => {
    setFailed(false);
    setWorking(true);
    try {
      const marked = await markCorners(source, side);
      if (closed.current) URL.revokeObjectURL(marked.photo.url);
      else setPicked(marked);
    } catch {
      setFailed(true);
    }
    setWorking(false);
  };

  const keep = (marked: CornerPhoto) => {
    let flat: FlatPhoto;
    try {
      flat = flatPhoto(marked);
    } catch {
      setFailed(true);
      return;
    }
    onCapture(flat.picture, flat.original);
  };

  return (
    <Dialog
      title={t(
        side === "spine" ? "intake.find.spine.add" : "intake.find.camera.title",
      )}
      onClose={onClose}
    >
      <div className="stack">
        {picked !== null ? (
          <PhotoCorners
            value={picked}
            disabled={working}
            onChange={setPicked}
          />
        ) : live ? (
          <div className="cover-camera">
            <video
              ref={video}
              muted
              playsInline
              aria-label={t("intake.find.camera.preview")}
            />
            <div
              className={`cover-camera__frame cover-camera__frame--${side}`}
              aria-hidden
            />
          </div>
        ) : (
          <p role="alert" className="notice notice--warn">
            <span>{t(`intake.find.camera.${state}`)}</span>
          </p>
        )}
        {live ? (
          <p role="status" className="m-0 text-center text-sm text-muted">
            {t(
              side === "spine" && state === "active"
                ? "intake.find.spine.active"
                : `intake.find.camera.${state}`,
            )}
          </p>
        ) : null}
        {failed ? (
          <p role="alert" className="notice notice--error">
            <span>{t("intake.find.camera.failed")}</span>
          </p>
        ) : null}
        <div className="flex flex-wrap items-center justify-center gap-3">
          {picked === null && !live ? null : (
            <button
              type="button"
              className="btn btn--primary"
              disabled={working || (picked === null && state !== "active")}
              onClick={() => {
                if (picked !== null) keep(picked);
                else if (video.current !== null) void mark(video.current);
              }}
            >
              <Icon name="camera" />
              {t(
                picked === null
                  ? "intake.find.camera.take"
                  : "intake.find.camera.usePicked",
              )}
            </button>
          )}
          {picked === null ? null : (
            <button
              type="button"
              className="btn btn--secondary"
              disabled={working}
              onClick={() => {
                setState("starting");
                setPicked(null);
              }}
            >
              {t("intake.find.camera.retake")}
            </button>
          )}
          <label className="btn btn--secondary">
            <Icon name="image" />
            {t("intake.find.camera.pick")}
            <input
              type="file"
              accept="image/*"
              className="sr-only"
              onChange={(event) => {
                const file = event.target.files?.[0];
                if (file !== undefined) void mark(file);
                event.target.value = "";
              }}
            />
          </label>
        </div>
      </div>
    </Dialog>
  );
}

function openCamera(): Promise<MediaStream> {
  // Missing on plain HTTP, whatever the DOM types say.
  const devices = (navigator as { mediaDevices?: MediaDevices }).mediaDevices;
  if (devices === undefined)
    return Promise.reject(new Error("The camera needs a secure connection."));
  return devices.getUserMedia({
    audio: false,
    video: {
      facingMode: { ideal: "environment" },
      width: { ideal: 1920 },
      height: { ideal: 1920 },
    },
  });
}
