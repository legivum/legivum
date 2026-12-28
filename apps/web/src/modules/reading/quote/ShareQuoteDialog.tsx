import { useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";

import { canvasToJpeg } from "../../../shared/platform/canvasJpeg";
import {
  canShareFile,
  saveFile,
  shareFile,
} from "../../../shared/platform/saveFile";
import {
  clothCount,
  parseCoverDesign,
  seedColor,
} from "../../../shared/ui/bookCloth";
import { Dialog } from "../../../shared/ui/Dialog";
import { Icon } from "../../../shared/ui/Icon";
import { getBookCover, readCoverPhoto } from "../../media";
import {
  drawQuotePicture,
  findRoom,
  pictureDesigns,
  pictureFonts,
  pictureSizes,
  type Cloth,
  type PictureDesign,
  type PictureSize,
  type QuotePicture,
} from "./quotePicture";
import type { ShareQuoteProps } from "./ShareQuote";

type BookFacts = Readonly<{
  author: string;
  coverDesign: string | null;
  /** Where the photograph of the cover is, if there is one. */
  photo: Readonly<{ libraryId: string; catalogEntryId: string }> | null;
}>;
const nothingKnown: BookFacts = { author: "", coverDesign: null, photo: null };

type Drawn =
  | Readonly<{ kind: "picture"; url: string; file: File }>
  | Readonly<{ kind: "no-room"; other: ReturnType<typeof findRoom> }>
  | Readonly<{ kind: "failed" }>;

export function ShareQuoteDialog({
  client,
  note,
  title,
  book,
  onClose,
}: ShareQuoteProps) {
  const { t } = useTranslation();
  const quote = note.quote ?? "";
  const libraryId = book?.libraryId;
  const copyId = book?.copyId;
  const [facts, setFacts] = useState<BookFacts | "failed" | null>(
    book === null ? nothingKnown : null,
  );
  const [design, setDesign] = useState<PictureDesign>("shelf");
  const [size, setSize] = useState<PictureSize>("normal");
  const [mark, setMark] = useState(true);
  const [wantsPhoto, setWantsPhoto] = useState(false);
  const [photo, setPhoto] = useState<ImageBitmap | "failed" | null>(null);
  const [drawn, setDrawn] = useState<Drawn | null>(null);
  const [message, setMessage] = useState<"saved" | "share" | "save" | null>(
    null,
  );
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (libraryId === undefined || copyId === undefined) return;
    const controller = new AbortController();
    const load = async (): Promise<BookFacts | "failed"> => {
      const { data } = await client.GET(
        "/api/v1/libraries/{libraryId}/copies/{copyId}",
        { params: { path: { libraryId, copyId } }, signal: controller.signal },
      );
      if (data === undefined) return "failed";
      const { catalogEntryId } = data;
      const cover = await getBookCover(
        client,
        libraryId,
        catalogEntryId,
        controller.signal,
      );
      return {
        author: data.authors.join(", "),
        coverDesign: data.coverDesign ?? null,
        photo:
          cover.kind === "ok" && cover.metadata.present
            ? { libraryId, catalogEntryId }
            : null,
      };
    };
    void load()
      .catch(() => "failed" as const)
      .then((found) => {
        if (!controller.signal.aborted) setFacts(found);
      });
    return () => {
      controller.abort();
    };
  }, [client, copyId, libraryId]);

  const known = facts === "failed" ? nothingKnown : facts;
  const photoPlace = known?.photo ?? null;
  useEffect(() => {
    if (!wantsPhoto || photoPlace === null || photo !== null) return;
    const controller = new AbortController();
    const load = async () => {
      const blob = await readCoverPhoto(
        client,
        photoPlace.libraryId,
        photoPlace.catalogEntryId,
        controller.signal,
      );
      return blob === null ? ("failed" as const) : createImageBitmap(blob);
    };
    void load()
      .catch(() => "failed" as const)
      .then((loaded) => {
        if (!controller.signal.aborted) setPhoto(loaded);
      });
    return () => {
      controller.abort();
    };
  }, [client, photo, photoPlace, wantsPhoto]);

  const page = note.page === null ? null : String(note.page);
  const picture = useMemo<QuotePicture | null>(() => {
    if (known === null) return null;
    const chosen = parseCoverDesign(known.coverDesign);
    return {
      quote,
      title,
      author: known.author,
      page:
        page === null
          ? null
          : { number: page, text: t("notes.picture.page", { page }) },
      binding: {
        ...clothColours(chosen?.color ?? seedColor(title)),
        style: chosen?.style ?? "classic",
      },
      neighbours: [1, 9, 6, 7, 0, 4, 8, 5, 13, 3].map(clothColours),
    };
  }, [known, page, quote, t, title]);

  const shownPhoto =
    wantsPhoto && design === "shelf" && photo !== "failed" ? photo : null;
  useEffect(() => {
    if (picture === null) return;
    let left = false;
    let url: string | null = null;
    const draw = async (): Promise<Drawn> => {
      await loadFonts(picture);
      const canvas = document.createElement("canvas");
      const options = { design, size, mark, photo: shownPhoto };
      if (!drawQuotePicture(canvas, picture, options))
        return { kind: "no-room", other: findRoom(picture, options) };
      const file = new File([canvasToJpeg(canvas, 0.93)], fileName(title), {
        type: "image/jpeg",
      });
      return { kind: "picture", file, url: URL.createObjectURL(file) };
    };
    void draw()
      .catch(() => ({ kind: "failed" }) as const)
      .then((result) => {
        if (result.kind === "picture") url = result.url;
        if (!left) setDrawn(result);
        else if (url !== null) URL.revokeObjectURL(url);
      });
    return () => {
      left = true;
      if (url !== null) URL.revokeObjectURL(url);
    };
  }, [design, mark, picture, shownPhoto, size, title]);

  const file = drawn?.kind === "picture" ? drawn.file : null;
  const mayShare = file !== null && canShareFile(file);
  const hand = async (kind: "share" | "save") => {
    if (file === null) return;
    setMessage(null);
    setBusy(true);
    try {
      if (kind === "share") await shareFile(file);
      else if (await saveFile(file)) setMessage("saved");
    } catch {
      setMessage(kind);
    } finally {
      setBusy(false);
    }
  };
  const nameOf = (other: { design: PictureDesign; size: PictureSize }) => ({
    design: t(`notes.picture.designs.${other.design}`),
    size: t(`notes.picture.sizes.${other.size}`),
  });

  return (
    <Dialog title={t("notes.picture.title")} onClose={onClose}>
      <div className="stack">
        <div
          className="grid h-[42dvh] min-h-48 place-items-center"
          aria-busy={drawn === null}
        >
          {drawn === null ? (
            <p role="status" className="status-text">
              {t("notes.picture.preparing")}
            </p>
          ) : drawn.kind === "picture" ? (
            <img
              src={drawn.url}
              alt={t("notes.picture.description", { quote, title })}
              className="max-h-[42dvh] max-w-full shadow-[var(--shadow-book)]"
            />
          ) : drawn.kind === "failed" ? (
            <p role="alert" className="notice notice--error">
              {t("notes.picture.failure.draw")}
            </p>
          ) : (
            <div role="alert" className="notice notice--warn">
              <span>
                {t(
                  drawn.other === null
                    ? "notes.picture.tooLong"
                    : "notes.picture.noRoom",
                )}
              </span>
              <OtherLook
                other={drawn.other}
                label={(other) => t("notes.picture.useOther", nameOf(other))}
                onUse={(other) => {
                  setDesign(other.design);
                  setSize(other.size);
                }}
              />
            </div>
          )}
        </div>
        <Choice
          label={t("notes.picture.design")}
          options={pictureDesigns}
          name={(option) => t(`notes.picture.designs.${option}`)}
          value={design}
          onChange={setDesign}
        />
        <Choice
          label={t("notes.picture.size")}
          options={pictureSizes}
          name={(option) => t(`notes.picture.sizes.${option}`)}
          value={size}
          onChange={setSize}
        />
        <div>
          <label className="choice">
            <input
              type="checkbox"
              checked={mark}
              onChange={(event) => {
                setMark(event.target.checked);
              }}
            />
            {t("notes.picture.mark")}
          </label>
          {photoPlace === null || design !== "shelf" ? null : (
            <label className="choice">
              <input
                type="checkbox"
                checked={wantsPhoto}
                onChange={(event) => {
                  setWantsPhoto(event.target.checked);
                  // A photo that did not load may be asked for again.
                  if (photo === "failed") setPhoto(null);
                }}
              />
              {t("notes.picture.photo")}
            </label>
          )}
        </div>
        {facts === "failed" ? (
          <p role="status" className="notice notice--warn">
            {t("notes.picture.bookFailed")}
          </p>
        ) : null}
        {wantsPhoto && design === "shelf" && photo === "failed" ? (
          <p role="alert" className="notice notice--warn">
            {t("notes.picture.photoFailed")}
          </p>
        ) : null}
        <p className="t-small t-muted m-0">{t("notes.picture.private")}</p>
        {message === null ? null : message === "saved" ? (
          <p role="status" className="notice notice--success">
            {t("notes.picture.saved")}
          </p>
        ) : (
          <p role="alert" className="notice notice--error">
            {t(`notes.picture.failure.${message}`)}
          </p>
        )}
        <div className="row">
          {mayShare ? (
            <button
              type="button"
              className="btn btn--primary"
              disabled={busy}
              onClick={() => void hand("share")}
            >
              <Icon name="share" />
              {t("notes.picture.share")}
            </button>
          ) : null}
          <button
            type="button"
            className={mayShare ? "btn btn--secondary" : "btn btn--primary"}
            disabled={busy || file === null}
            onClick={() => void hand("save")}
          >
            {t("notes.picture.save")}
          </button>
        </div>
      </div>
    </Dialog>
  );
}

type Look = Readonly<{ design: PictureDesign; size: PictureSize }>;

function OtherLook({
  other,
  label,
  onUse,
}: Readonly<{
  other: Look | null;
  label: (other: Look) => string;
  onUse: (other: Look) => void;
}>) {
  return other === null ? null : (
    <button
      type="button"
      className="btn btn--secondary btn--sm"
      onClick={() => {
        onUse(other);
      }}
    >
      {label(other)}
    </button>
  );
}

function Choice<Option extends string>({
  label,
  options,
  name,
  value,
  onChange,
}: Readonly<{
  label: string;
  options: readonly Option[];
  name: (option: Option) => string;
  value: Option;
  onChange: (option: Option) => void;
}>) {
  return (
    <div
      className="segmented justify-self-start"
      role="group"
      aria-label={label}
    >
      {options.map((option) => (
        <button
          key={option}
          type="button"
          aria-pressed={value === option}
          onClick={() => {
            onChange(option);
          }}
        >
          {name(option)}
        </button>
      ))}
    </div>
  );
}

/** The colours of a binding, from the same classes that draw it on a page. */
function clothColours(index: number): Cloth {
  const probe = document.createElement("span");
  probe.className = `cloth-${String(index % clothCount)}`;
  document.body.append(probe);
  const style = getComputedStyle(probe);
  const colours = {
    cloth: style.getPropertyValue("--cloth").trim() || "#1f4d3d",
    foil: style.getPropertyValue("--foil").trim() || "#e6d7a9",
  };
  probe.remove();
  return colours;
}

/** A canvas does not wait for fonts. They come from the app itself. */
async function loadFonts({ quote, title, author }: QuotePicture) {
  const text = `${quote}${title}${author} Legivum`;
  await Promise.all(
    [pictureFonts.book, pictureFonts.ui].map((family) =>
      // Without its font the picture is still readable in another one.
      document.fonts.load(`400 40px ${family}`, text).catch(() => []),
    ),
  );
}

function fileName(title: string): string {
  const plain = title
    .replace(/[\p{Cc}\\/:*?"<>|]/gu, " ")
    .replace(/\s+/gu, " ")
    .replace(/^[. ]+|[. ]+$/gu, "");
  const short = Array.from(plain).slice(0, 80).join("").trim();
  return `${short === "" ? "legivum" : short}.jpg`;
}
