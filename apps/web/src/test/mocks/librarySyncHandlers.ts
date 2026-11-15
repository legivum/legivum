import { HttpResponse, http } from "msw";
import type { components } from "../../shared/api/generated/schema";

type Library = components["schemas"]["LibraryListItemResponse"];
/** Static-list protocol fixture; dynamic journal/race tests supply their own feed. */
export function libraryFeed(items: () => readonly Library[]) {
  const epoch = crypto.randomUUID();
  return http.get("/api/v1/sync/libraries", ({ request }) => {
    const cursor = new URL(request.url).searchParams.get("cursor");
    if (cursor !== null && !cursor.startsWith(`${epoch}_`))
      return HttpResponse.json(
        { code: "legivum.sync.cursor_stale" },
        { status: 410 },
      );
    return HttpResponse.json(
      cursor === null
        ? {
            phase: "Baseline",
            items: items()
              .slice(0, 100)
              .map((library, index) => ({
                libraryId: library.id,
                state: "Upserted",
                version: (index + 1).toString(),
                library,
              })),
            nextCursor: `${epoch}_baseline`,
            hasMore: true,
            offlineAccessExpiresAt: null,
          }
        : {
            phase: "Changes",
            items: [],
            nextCursor: `${epoch}_${crypto.randomUUID()}`,
            hasMore: false,
            offlineAccessExpiresAt: new Date(
              Date.now() + 30 * 24 * 60 * 60_000,
            ).toISOString(),
          },
    );
  });
}
