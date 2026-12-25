import { useEffect, useState } from "react";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCover, getBookCoverBytes } from "../api/bookCoverApi";
import { keepPicture, keepPicturesFor, keptPicture } from "../api/coverCache";
import type { BookSide } from "../photo/corners";

/** What a list already says about a book's photo. */
export type KnownPhoto = Readonly<{
  present: boolean;
  revision: number | string;
}>;

export function PrivateBookCover({
  client,
  libraryId,
  catalogEntryId,
  refreshVersion,
  offline,
  side = "front",
  known,
}: Readonly<{
  client: LegivumApiClient;
  libraryId: string;
  catalogEntryId: string;
  /** Increment to ask again; not needed for what a list says. */
  refreshVersion: number;
  offline: boolean;
  side?: BookSide;
  /** Without it the server is asked whether there is a photo. */
  known?: KnownPhoto | undefined;
}>) {
  const book = `${libraryId}/${catalogEntryId}/${side}`;
  const present = known?.present ?? true;
  const revision = known?.revision;
  const [image, setImage] = useState<{
    book: string;
    client: LegivumApiClient;
    url: string;
  } | null>(() => {
    const url =
      revision === undefined
        ? null
        : keptPicture(client, `${book}/${String(revision)}`);
    return url === null ? null : { book, client, url };
  });

  useEffect(() => {
    keepPicturesFor(client);
    if (offline || !present) return;
    const controller = new AbortController();
    const cancelled = () => controller.signal.aborted;
    const show = (url: string) => {
      setImage((current) =>
        current?.url === url && current.client === client
          ? current
          : { book, client, url },
      );
    };
    const load = async () => {
      let version = revision;
      if (version === undefined) {
        const answer = await getBookCover(
          client,
          libraryId,
          catalogEntryId,
          controller.signal,
        );
        if (cancelled() || answer.kind !== "ok") return;
        const { metadata } = answer;
        if (side === "spine" ? !metadata.spinePresent : !metadata.present) {
          setImage(null);
          return;
        }
        version = metadata.revision;
      }
      const key = `${book}/${String(version)}`;
      const kept = keptPicture(client, key);
      if (kept !== null) {
        show(kept);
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
      show(keepPicture(client, key, content.blob));
    };
    void load();
    return () => {
      controller.abort();
    };
  }, [
    book,
    catalogEntryId,
    client,
    libraryId,
    offline,
    present,
    refreshVersion,
    revision,
    side,
  ]);

  // An older photo of the same book stays until the new one is here.
  if (offline || !present || image?.book !== book || image.client !== client)
    return null;
  return (
    <img
      src={image.url}
      alt=""
      className="absolute inset-0 z-10 h-full w-full object-cover"
      decoding="async"
    />
  );
}
