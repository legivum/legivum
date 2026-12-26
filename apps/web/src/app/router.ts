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
  LibraryInvitationsRoute,
  LibraryPublishersRoute,
  readAndClearJoinCredential,
} from "../modules/libraries";
import { ReadingDetailRoute, ReadingRoute } from "../modules/reading";
import { BookIntakeRoute } from "../modules/intake";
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
        path: "libraries/:libraryId/publishers",
        Component: LibraryPublishersRoute,
      },
      {
        path: "libraries/:libraryId/copies/:copyId",
        Component: CopyDetailRoute,
      },
      {
        path: "libraries/:libraryId/invitations",
        Component: LibraryInvitationsRoute,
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
        path: "reading/:readingId",
        Component: ReadingDetailRoute,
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
