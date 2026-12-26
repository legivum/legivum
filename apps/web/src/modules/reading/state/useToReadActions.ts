import { useCallback, useMemo } from "react";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";

import { createUuidV7 } from "../../../offline/uuidV7";
import type { LegivumApiClient } from "../../../shared/api/apiClient";
import { useToast } from "../../../shared/ui/toastContext";
import {
  addToReadEntry,
  getToReadWorks,
  removeToReadEntry,
  restoreToReadEntry,
  type ToReadFailureKind,
} from "../api/toReadApi";
import { announceToReadChange } from "./toReadChanges";

export function toReadFailure(t: TFunction, kind: ToReadFailureKind): string {
  switch (kind) {
    case "conflict":
      return t("toRead.failure.conflict");
    case "already-listed":
      return t("toRead.failure.alreadyListed");
    case "full":
      return t("toRead.failure.full");
    case "not-found":
      return t("toRead.failure.notFound");
    case "invalid":
      return t("toRead.failure.invalid");
    default:
      return t("toRead.failure.error");
  }
}

// Adding to the list and taking off it, with a notice that offers to undo.
export function useToReadActions(client: LegivumApiClient) {
  const { t } = useTranslation();
  const notify = useToast();

  const fail = useCallback(
    (kind: ToReadFailureKind) => {
      if (kind !== "unauthorized") {
        notify(toReadFailure(t, kind), undefined, true);
      }
    },
    [notify, t],
  );

  const putBack = useCallback(
    (entryId: string, title: string) => ({
      label: t("toRead.undo"),
      onSelect: () => {
        void restoreToReadEntry(client, entryId).then((outcome) => {
          announceToReadChange();
          if (outcome.kind === "ok") notify(t("toRead.putBack", { title }));
          else fail(outcome.kind);
        });
      },
    }),
    [client, fail, notify, t],
  );

  const addBook = useCallback(
    async (catalogEntryId: string, title: string) => {
      const outcome = await addToReadEntry(client, createUuidV7(), {
        targetKind: "LibraryCatalogEntry",
        targetId: catalogEntryId,
      });
      announceToReadChange();
      if (outcome.kind !== "ok") {
        fail(outcome.kind);
        return;
      }
      notify(
        t(outcome.added ? "toRead.added" : "toRead.alreadyOn", { title }),
        { label: t("toRead.open"), to: "/reading" },
      );
    },
    [client, fail, notify, t],
  );

  const remove = useCallback(
    async (entryId: string, revision: number | string, title: string) => {
      const outcome = await removeToReadEntry(client, entryId, revision);
      announceToReadChange();
      if (outcome.kind !== "ok") {
        fail(outcome.kind);
        return false;
      }
      notify(t("toRead.removed", { title }), putBack(entryId, title));
      return true;
    },
    [client, fail, notify, putBack, t],
  );

  // The server takes a finished book off the list. This finds out whether that
  // happened for the reading just finished, and how to undo it.
  const findFinished = useCallback(
    async (attemptId: string | undefined) => {
      const works = await getToReadWorks(client);
      const entry = works?.recentlyFinished.find(
        (candidate) => candidate.attemptId === attemptId,
      );
      if (entry === undefined) return null;
      announceToReadChange();
      return { title: entry.title, undo: putBack(entry.entryId, entry.title) };
    },
    [client, putBack],
  );

  const noticeFinished = useCallback(
    async (attemptId: string | undefined) => {
      const finished = await findFinished(attemptId);
      if (finished === null) return;
      notify(t("toRead.finished", { title: finished.title }), finished.undo);
    },
    [findFinished, notify, t],
  );

  return useMemo(
    () => ({ addBook, remove, findFinished, noticeFinished, fail }),
    [addBook, fail, findFinished, noticeFinished, remove],
  );
}
