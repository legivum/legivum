// Private, library-scoped book covers: the authenticated cover API and the
// image that overlays a generated binding. Libraries, search and reading all
// show covers, so this lives outside any one of them.
export { PrivateBookCover } from "./components/PrivateBookCover";
export {
  deleteBookCover,
  getBookCover,
  putBookCover,
  setBookCoverDesign,
  type BookCoverFailure,
  type BookCoverMetadata,
} from "./api/bookCoverApi";
