import { createBrowserRouter, type RouteObject } from "react-router";

import { HomeRoute, LoginRoute, SetupRoute } from "../modules/identity-access";
import {
  CopyDetailRoute,
  LibrariesRoute,
  LibraryBooksRoute,
} from "../modules/libraries";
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
        Component: HomeRoute,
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
        path: "libraries",
        Component: LibrariesRoute,
      },
      {
        path: "libraries/:libraryId/books",
        Component: LibraryBooksRoute,
      },
      {
        path: "libraries/:libraryId/copies/:copyId",
        Component: CopyDetailRoute,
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
