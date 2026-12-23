import { useEffect, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCover, getBookCoverBytes } from "../api/bookCoverApi";
import type { BookSide } from "../photo/corners";

export function PrivateBookCover({
  client,
  libraryId,
  catalogEntryId,
  refreshVersion,
  offline,
  side = "front",
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  refreshVersion: number;
  offline: boolean;
  /** Lists already say which books have a photographed spine. */
  side?: BookSide;
}>) {
  const [image, setImage] = useState<{
    key: string;
    client: LegivumApiClient;
    url: string;
  } | null>(null);
  const key = `${libraryId}/${catalogEntryId}/${side}/${String(refreshVersion)}`;

  useEffect(() => {
    if (offline) return;
    const controller = new AbortController();
    const cancelled = () => controller.signal.aborted;
    const urls = new Set<string>();
    const load = async () => {
      if (side === "front") {
        const metadata = await getBookCover(
          client,
          libraryId,
          catalogEntryId,
          controller.signal,
        );
        if (cancelled() || metadata.kind !== "ok" || !metadata.metadata.present)
          return;
      }
      const content = await getBookCoverBytes(
        client,
        libraryId,
        catalogEntryId,
        side,
        controller.signal,
      );
      if (cancelled() || content.kind !== "ok") return;
      const url = URL.createObjectURL(content.blob);
      urls.add(url);
      setImage({ key, client, url });
    };
    void load();
    return () => {
      controller.abort();
      for (const url of urls) URL.revokeObjectURL(url);
    };
  }, [catalogEntryId, client, key, libraryId, offline, side]);

  if (offline || image?.key !== key || image.client !== client) return null;
  return (
    <img
      src={image.url}
      alt=""
      className="absolute inset-0 z-10 h-full w-full object-cover"
      decoding="async"
    />
  );
}
