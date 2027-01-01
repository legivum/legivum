import { createBrowserRouter, type RouteObject } from "react-router";

import {
  LoginRoute,
  ResetPasswordRoute,
  SetupRoute,
} from "../modules/identity-access";
import {
  CopyDetailRoute,
  JoinRoute,
  LibrariesRoute,
  LibraryBooksRoute,
  loadLibraryCategoriesRoute,
  loadLibraryInvitationsRoute,
  loadLibraryNamesRoutes,
  readAndClearJoinCredential,
} from "../modules/libraries";
import {
  loadReadingNotesRoute,
  ReadingDetailRoute,
  ReadingRoute,
} from "../modules/reading";
import { BookIntakeRoute } from "../modules/intake";
import { loadPhoneRoutes } from "../modules/phone";
import { SearchRoute } from "../modules/search";
import { AppHome } from "./routes/home/HomeDesk";
import { AppShell } from "./shell/AppShell";
import { RouteErrorBoundary } from "./shell/RouteErrorBoundary";
import { RoutePending } from "./shell/RoutePending";

export const appRoutes = [
  {
    path: "/",
    Component: AppShell,
    ErrorBoundary: RouteErrorBoundary,
    children: [
      {
        index: true,
        Component: AppHome,
      },
      {
        path: "login",
        Component: LoginRoute,
      },
      {
        path: "setup",
        Component: SetupRoute,
      },
      {
        path: "reset-password",
        Component: ResetPasswordRoute,
      },
      {
        path: "libraries",
        Component: LibrariesRoute,
      },
      {
        path: "libraries/:libraryId/books",
        Component: LibraryBooksRoute,
      },
      {
        path: "libraries/:libraryId/intake",
        Component: BookIntakeRoute,
      },
      {
        path: "libraries/:libraryId/import",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await import("../modules/import")).ImportRoute,
        }),
      },
      {
        path: "libraries/:libraryId/publishers",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadLibraryNamesRoutes()).LibraryPublishersRoute,
        }),
      },
      {
        path: "libraries/:libraryId/categories",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadLibraryCategoriesRoute())
            .LibraryCategoriesRoute,
        }),
      },
      {
        path: "libraries/:libraryId/authors",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadLibraryNamesRoutes()).LibraryAuthorsRoute,
        }),
      },
      {
        path: "libraries/:libraryId/copies/:copyId",
        Component: CopyDetailRoute,
      },
      {
        path: "libraries/:libraryId/invitations",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadLibraryInvitationsRoute())
            .LibraryInvitationsRoute,
        }),
      },
      {
        path: "join",
        Component: JoinRoute,
        loader: () => readAndClearJoinCredential(),
      },
      {
        path: "reading",
        Component: ReadingRoute,
      },
      {
        path: "reading/notes",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadReadingNotesRoute()).ReadingNotesRoute,
        }),
      },
      {
        path: "reading/:readingId",
        Component: ReadingDetailRoute,
      },
      {
        path: "export",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await import("../modules/export")).ExportRoute,
        }),
      },
      {
        path: "assistants",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await import("../modules/assistants")).AssistantsRoute,
        }),
      },
      {
        path: "assistants/connect",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await import("../modules/assistants"))
            .ConnectAssistantRoute,
        }),
      },
      {
        path: "with-a-server",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadPhoneRoutes()).WithServerRoute,
        }),
      },
      {
        path: "backup",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadPhoneRoutes()).BackupRoute,
        }),
      },
      {
        path: "move",
        HydrateFallback: RoutePending,
        lazy: async () => ({
          Component: (await loadPhoneRoutes()).MoveRoute,
        }),
      },
      {
        path: "search",
        Component: SearchRoute,
      },
      {
        path: "*",
        HydrateFallback: RoutePending,
        lazy: () => import("./routes/not-found/route"),
      },
    ],
  },
] satisfies RouteObject[];

export function createAppRouter(): ReturnType<typeof createBrowserRouter> {
  return createBrowserRouter(appRoutes);
}
