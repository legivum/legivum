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
    <section className="section" aria-labelledby="members-title">
      <div className="section__head">
        <h2 id="members-title" className="t-h2">
          {t("invitations.members.title")}
        </h2>
      </div>

      {state === "loading" ? (
        <p role="status" className="pending-state">
          {t("invitations.members.loading")}
        </p>
      ) : state !== "ready" ? (
        <div role="alert" className="error-state">
          <p>
            {state === "error"
              ? t("invitations.members.error")
              : t("invitations.members.unavailable")}
          </p>
          {state === "error" ? (
            <button
              type="button"
              onClick={() => void load()}
              className="btn btn--primary mt-3"
            >
              {t("libraries.list.retry")}
            </button>
          ) : null}
        </div>
      ) : (
        <>
          <ul className="item-list">
            {members.map((member) => {
              const owner = member.role === "Owner";
              const busy = busyAccountId === member.accountId;
              return (
                <li key={member.accountId}>
                  <div className="item-row">
                    <span className="avatar" aria-hidden>
                      {member.username.slice(0, 1).toLocaleUpperCase()}
                    </span>
                    <div className="min-w-0">
                      <p className="m-0 truncate font-semibold">
                        {member.username}
                      </p>
                      <p className="item-row__meta">
                        {t("invitations.members.joined", {
                          date: new Intl.DateTimeFormat(i18n.language, {
                            dateStyle: "medium",
                          }).format(new Date(member.joinedAt)),
                        })}
                      </p>
                    </div>
                    <div className="item-row__end flex-wrap justify-end">
                      {owner ? (
                        <span className="marker marker--brand">
                          {t("invitations.members.owner")}
                        </span>
                      ) : (
                        <>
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
                            className="input w-auto"
                          >
                            <option value="Admin">
                              {t("libraries.roles.admin")}
                            </option>
                            <option value="Editor">
                              {t("libraries.roles.editor")}
                            </option>
                            <option value="Viewer">
                              {t("libraries.roles.viewer")}
                            </option>
                          </select>
                          <button
                            type="button"
                            disabled={busyAccountId !== null}
                            onClick={() => void remove(member)}
                            className="btn btn--danger btn--sm"
                          >
                            {busy
                              ? t("invitations.members.working")
                              : pendingRemovalId === member.accountId
                                ? t("invitations.members.confirmRemove")
                                : t("invitations.members.remove")}
                          </button>
                        </>
                      )}
                    </div>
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
              className="btn btn--secondary mt-5"
            >
              {loadingMore
                ? t("libraries.list.loadingMore")
                : t("libraries.list.loadMore")}
            </button>
          )}
        </>
      )}
      {message === null ? null : (
        <p role="status" className="status-text mt-3">
          {message}
        </p>
      )}
    </section>
  );
}
