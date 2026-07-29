import { createBrowserRouter, type RouteObject } from "react-router";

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
        HydrateFallback: RoutePending,
        lazy: () => import("./routes/home/route"),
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
