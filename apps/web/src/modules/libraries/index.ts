export { LibrariesRoute } from "./routes/LibrariesRoute";
export { LibraryBooksRoute } from "./routes/LibraryBooksRoute";
export { CopyDetailRoute } from "./routes/CopyDetailRoute";
export { JoinRoute } from "./routes/JoinRoute";
export { readAndClearJoinCredential } from "./routes/joinCredential";
// Seldom opened, so the browser reads their code only when they are. The
// service worker still keeps it, so they open without a connection too.
export const loadLibraryCategoriesRoute = () =>
  import("./routes/LibraryCategoriesRoute");
export const loadLibraryNamesRoutes = () =>
  import("./routes/LibraryNamesRoute");
export const loadLibraryInvitationsRoute = () =>
  import("./routes/LibraryInvitationsRoute");
export {
  addLibraryBook,
  reuseSharedBook,
  searchSharedEditions,
  type AddBookRequest,
  type SharedEditionSearchItem,
} from "./api/libraryApi";
export {
  listLibraries,
  listLibraryLocations,
  createLibraryLocation,
  type LibraryListItem,
  type LibraryLocation,
  type CreateLocationRequest,
  type LocationListOutcome,
  type CreateLocationOutcome,
} from "./api/libraryApi";
export { CopyFields } from "./components/CopyFields";
export {
  copyBindings,
  copyDetailFields,
  copyDetailValues,
  noCopyDetails,
  type CopyDetailFields,
} from "./copyDetails";
export { heightText, parseHeight, seriesText } from "./bookSize";
export { lettersOf } from "./nameGroups";
export { LibraryShortcuts } from "./components/LibraryListStates";
export {
  mayEditBooks,
  readLibraryState,
  useLibrarySummary,
} from "./state/useLibrarySummary";
