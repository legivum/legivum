import { useEffect, useState } from "react";

import { useLocalDataStore } from "../../../offline";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { getBookCover, getBookCoverBytes } from "../api/bookCoverApi";
import {
  askedJustNow,
  forgetPicture,
  keepPicture,
  keepPicturesFor,
  keptPicture,
  noteAsked,
  type KeptPicture,
} from "../api/coverCache";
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
  /** Shows what this device has and asks nobody. */
  offline: boolean;
  side?: BookSide;
  /** Without it the server is asked whether there is a photo. */
  known?: KnownPhoto | undefined;
}>) {
  const { store } = useLocalDataStore();
  const book = `${libraryId}/${catalogEntryId}/${side}`;
  const present = known?.present ?? true;
  const revision = known === undefined ? undefined : String(known.revision);
  const [image, setImage] = useState<
    | (KeptPicture & {
        book: string;
        client: LegivumApiClient;
        /** Here before the page was drawn, so both can appear together. */
        atOnce: boolean;
      })
    | null
  >(() => {
    const kept =
      keptPicture(client, book, revision) ?? keptPicture(client, book);
    return kept === null ? null : { ...kept, book, client, atOnce: true };
  });

  useEffect(() => {
    keepPicturesFor(client);
    if (!present) return;
    const controller = new AbortController();
    const cancelled = () => controller.signal.aborted;
    const place = { libraryId, catalogEntryId, side };
    const show = (picture: KeptPicture) => {
      setImage((current) =>
        current?.url === picture.url && current.client === client
          ? current
          : { ...picture, book, client, atOnce: false },
      );
    };
    const load = async () => {
      // First whatever is here: in memory, or from the device.
      let shown =
        keptPicture(client, book, revision) ?? keptPicture(client, book);
      if (shown === null && store !== null) {
        const saved = await store.readPicture(place).catch(() => null);
        if (cancelled()) return;
        if (saved !== null)
          shown = keepPicture(
            client,
            book,
            saved.revision,
            new Blob([saved.bytes], { type: "image/jpeg" }),
          );
      }
      if (shown !== null) show(shown);
      if (offline) return;

      // Then whether there is a newer one.
      let newest = revision;
      if (newest === undefined) {
        if (shown !== null && refreshVersion === 0 && askedJustNow(book))
          return;
        const answer = await getBookCover(
          client,
          libraryId,
          catalogEntryId,
          controller.signal,
        );
        if (cancelled() || answer.kind !== "ok") return;
        const { metadata } = answer;
        noteAsked(book);
        if (side === "spine" ? !metadata.spinePresent : !metadata.present) {
          setImage(null);
          forgetPicture(book);
          await store?.removePicture(place).catch(() => undefined);
          return;
        }
        newest = String(metadata.revision);
      }
      if (shown?.revision === newest) return;
      const content = await getBookCoverBytes(
        client,
        libraryId,
        catalogEntryId,
        side,
        controller.signal,
      );
      if (cancelled() || content.kind !== "ok") return;
      show(keepPicture(client, book, newest, content.blob));
      await store?.savePicture({
        ...place,
        revision: newest,
        bytes: await content.blob.arrayBuffer(),
      });
    };
    void load().catch(() => {
      // The drawn cover stays.
    });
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
    store,
  ]);

  // An older photo of the same book stays until the new one is here.
  if (!present || image?.book !== book || image.client !== client) return null;
  return (
    <img
      src={image.url}
      alt=""
      className="absolute inset-0 z-10 h-full w-full object-cover"
      // Otherwise the drawn cover would show for a moment on every page.
      decoding={image.atOnce ? "sync" : "async"}
    />
  );
}
