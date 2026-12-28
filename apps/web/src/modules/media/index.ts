// Private, library-scoped book covers: the authenticated cover API and the
// image that overlays a generated binding. Libraries, search and reading all
// show covers, so this lives outside any one of them.
export {
  PrivateBookCover,
  type KnownPhoto,
} from "./components/PrivateBookCover";
export { keepPicturesFor } from "./api/coverCache";
export {
  deleteBookCover,
  getBookCover,
  putBookCover,
  readCoverPhoto,
  setBookCoverDesign,
  type BookCoverFailure,
  type BookCoverMetadata,
} from "./api/bookCoverApi";
export type { BookSide } from "./photo/corners";
export { CoverCamera } from "./photo/CoverCamera";
export { PhotoCorners } from "./photo/PhotoCorners";
export {
  flatPhoto,
  markCorners,
  type CornerPhoto,
  type FlatPhoto,
} from "./photo/findCorners";
