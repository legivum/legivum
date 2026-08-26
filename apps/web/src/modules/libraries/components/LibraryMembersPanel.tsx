import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";

import type { LegivumApiClient } from "../../../shared/api/apiClient";
import {
  changeLibraryMemberRole,
  listLibraryMembers,
  removeLibraryMember,
  type LibraryMember,
} from "../api/libraryApi";

type PanelState = "loading" | "ready" | "forbidden" | "unavailable" | "error";
type ManagedRole = "Admin" | "Editor" | "Viewer";

export function LibraryMembersPanel({
  client,
  libraryId,
}: Readonly<{ client: LegivumApiClient; libraryId: string }>) {
  const { t, i18n } = useTranslation();
  const [members, setMembers] = useState<readonly LibraryMember[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [state, setState] = useState<PanelState>("loading");
  const [busyAccountId, setBusyAccountId] = useState<string | null>(null);
  const [pendingRemovalId, setPendingRemovalId] = useState<string | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const [message, setMessage] = useState<string | null>(null);
  const requestVersion = useRef(0);

  const load = useCallback(
    async (cursor?: string) => {
      const version = ++requestVersion.current;
      if (cursor === undefined) setState("loading");
      else setLoadingMore(true);
      const outcome = await listLibraryMembers(client, libraryId, cursor);
      if (version !== requestVersion.current) return;
      setLoadingMore(false);
      if (outcome.kind !== "ok") {
        setState(
          outcome.kind === "forbidden"
            ? "forbidden"
            : outcome.kind === "not-found"
              ? "unavailable"
              : "error",
        );
        return;
      }
      setMembers((current) =>
        cursor === undefined ? outcome.items : [...current, ...outcome.items],
      );
      setNextCursor(outcome.nextCursor);
      setState("ready");
    },
    [client, libraryId],
  );

  useEffect(() => {
    queueMicrotask(() => void load());
    return () => {
      requestVersion.current += 1;
    };
  }, [load]);

  const changeRole = async (member: LibraryMember, role: ManagedRole) => {
    if (busyAccountId !== null || member.role === role) return;
    setPendingRemovalId(null);
    setBusyAccountId(member.accountId);
    setMessage(null);
    const outcome = await changeLibraryMemberRole(
      client,
      libraryId,
      member.accountId,
      role,
    );
    if (outcome === "changed") {
      setMembers((current) =>
        current.map((item) =>
          item.accountId === member.accountId ? { ...item, role } : item,
        ),
      );
      setMessage(
        t("invitations.members.roleChanged", { username: member.username }),
      );
    } else {
      setMessage(t(`invitations.members.results.${outcome}`));
    }
    setBusyAccountId(null);
  };

  const remove = async (member: LibraryMember) => {
    if (busyAccountId !== null) return;
    if (pendingRemovalId !== member.accountId) {
      setPendingRemovalId(member.accountId);
      setMessage(
        t("invitations.members.confirming", { username: member.username }),
      );
      return;
    }
    setBusyAccountId(member.accountId);
    setMessage(null);
    const outcome = await removeLibraryMember(
      client,
      libraryId,
      member.accountId,
    );
    if (outcome === "removed") {
      setMembers((current) =>
        current.filter((item) => item.accountId !== member.accountId),
      );
      setMessage(
        t("invitations.members.removed", { username: member.username }),
      );
    } else {
      setMessage(t(`invitations.members.results.${outcome}`));
    }
    setPendingRemovalId(null);
    setBusyAccountId(null);
  };

  return (
    <section
      className="mt-12 border-t border-line pt-8"
      aria-labelledby="members-title"
    >
      <div>
        <p className="text-sm font-semibold uppercase tracking-eyebrow text-brand">
          {t("invitations.members.eyebrow")}
        </p>
        <h2
          id="members-title"
          className="mt-2 font-display text-3xl font-semibold text-ink"
        >
          {t("invitations.members.title")}
        </h2>
        <p className="mt-2 max-w-2xl leading-7 text-muted">
          {t("invitations.members.description")}
        </p>
      </div>

      {state === "loading" ? (
        <p
          role="status"
          className="mt-5 rounded-2xl border border-line bg-paper p-6 text-muted"
        >
          {t("invitations.members.loading")}
        </p>
      ) : state !== "ready" ? (
        <div
          role="alert"
          className="mt-5 rounded-2xl border border-line bg-paper p-6"
        >
          <p className="font-semibold text-ink">
            {state === "error"
              ? t("invitations.members.error")
              : t("invitations.members.unavailable")}
          </p>
          {state === "error" ? (
            <button
              type="button"
              onClick={() => void load()}
              className="mt-4 min-h-11 text-sm font-semibold text-brand underline"
            >
              {t("libraries.list.retry")}
            </button>
          ) : null}
        </div>
      ) : (
        <>
          <ul className="mt-6 grid gap-3">
            {members.map((member) => {
              const owner = member.role === "Owner";
              const busy = busyAccountId === member.accountId;
              return (
                <li
                  key={member.accountId}
                  className="rounded-2xl border border-line bg-paper/80 p-5 shadow-sm"
                >
                  <div className="flex flex-col gap-4 md:flex-row md:items-center md:justify-between">
                    <div className="min-w-0">
                      <p className="truncate font-semibold text-ink">
                        {member.username}
                      </p>
                      <p className="mt-1 text-sm text-muted">
                        {t("invitations.members.joined", {
                          date: new Intl.DateTimeFormat(i18n.language, {
                            dateStyle: "medium",
                          }).format(new Date(member.joinedAt)),
                        })}
                      </p>
                    </div>
                    {owner ? (
                      <span className="w-fit rounded-full bg-brand-soft px-3 py-1 text-xs font-semibold text-brand">
                        {t("invitations.members.owner")}
                      </span>
                    ) : (
                      <div className="flex flex-col gap-3 sm:flex-row sm:items-end">
                        <label className="text-sm font-semibold text-ink">
                          {t("invitations.members.role")}
                          <select
                            aria-label={t("invitations.members.roleFor", {
                              username: member.username,
                            })}
                            value={member.role}
                            disabled={busyAccountId !== null}
                            onChange={(event) =>
                              void changeRole(
                                member,
                                event.target.value as ManagedRole,
                              )
                            }
                            className="mt-1 block min-h-11 min-w-36 rounded-xl border border-line bg-canvas px-3 text-ink disabled:opacity-60"
                          >
                            <option value="Admin">Admin</option>
                            <option value="Editor">Editor</option>
                            <option value="Viewer">Viewer</option>
                          </select>
                        </label>
                        <button
                          type="button"
                          disabled={busyAccountId !== null}
                          onClick={() => void remove(member)}
                          className="inline-flex min-h-11 w-fit items-center rounded-full border border-danger/40 px-5 text-sm font-semibold text-danger disabled:opacity-60"
                        >
                          {busy
                            ? t("invitations.members.working")
                            : pendingRemovalId === member.accountId
                              ? t("invitations.members.confirmRemove")
                              : t("invitations.members.remove")}
                        </button>
                      </div>
                    )}
                  </div>
                </li>
              );
            })}
          </ul>
          {nextCursor === null ? null : (
            <button
              type="button"
              disabled={loadingMore}
              onClick={() => void load(nextCursor)}
              className="mt-5 inline-flex min-h-11 items-center rounded-full border border-line bg-paper px-6 text-sm font-semibold text-ink"
            >
              {loadingMore
                ? t("libraries.list.loadingMore")
                : t("libraries.list.loadMore")}
            </button>
          )}
        </>
      )}
      {message === null ? null : (
        <p role="status" className="mt-5 text-sm font-semibold text-muted">
          {message}
        </p>
      )}
    </section>
  );
}
