import type { CoverStyle } from "../../../shared/ui/bookCloth";
import { brandBody, brandBox, brandSpine } from "../../../shared/ui/brandPaths";
import { clampText, fitText, type TextBlock } from "./textLayout";

// Draws a quote as a picture to share. A picture looks the same whatever theme
// its reader uses, so its colours are fixed here and do not follow the tokens.

export const pictureDesigns = ["shelf", "page", "binding", "night"] as const;
export type PictureDesign = (typeof pictureDesigns)[number];
export const pictureSizes = ["normal", "story"] as const;
export type PictureSize = (typeof pictureSizes)[number];

export type Cloth = Readonly<{ cloth: string; foil: string }>;
export type QuotePicture = Readonly<{
  quote: string;
  title: string;
  /** Empty when nobody is known. */
  author: string;
  page: Readonly<{ number: string; text: string }> | null;
  /** The book's own binding, as the app draws it. */
  binding: Cloth & Readonly<{ style: CoverStyle }>;
  /** Bindings for the other books on the shelf; they are nobody's books. */
  neighbours: readonly Cloth[];
}>;
export type PictureOptions = Readonly<{
  design: PictureDesign;
  size: PictureSize;
  /** The small Legivum mark. */
  mark: boolean;
  /** A photograph for the cover on the shelf. */
  photo: ImageBitmap | null;
}>;

export const pictureFonts = {
  book: '"Literata Variable", Georgia, serif',
  ui: '"Atkinson Hyperlegible Next Variable", system-ui, sans-serif',
} as const;

const WIDTH = 1080;
const HEIGHTS = { normal: 1350, story: 1920 } as const;
/** On a phone this is about as large as the app's small text. */
const SMALLEST = 34;

type Context = CanvasRenderingContext2D;
type Stop = readonly [offset: number, colour: string];
type Box = Readonly<{ x: number; y: number; width: number; height: number }>;
type Draw = (
  context: Context,
  height: number,
  picture: QuotePicture,
  options: PictureOptions,
) => boolean;

/** Draws the picture, or returns `false` when the quote does not fit readably. */
export function drawQuotePicture(
  canvas: HTMLCanvasElement,
  picture: QuotePicture,
  options: PictureOptions,
): boolean {
  canvas.width = WIDTH;
  canvas.height = HEIGHTS[options.size];
  const context = canvas.getContext("2d");
  if (context === null) throw new Error("The picture could not be drawn.");
  return designs[options.design](context, canvas.height, picture, options);
}

/** Another look with room for a quote that is too long for the chosen one. */
export function findRoom(
  picture: QuotePicture,
  options: PictureOptions,
): Readonly<{ design: PictureDesign; size: PictureSize }> | null {
  const canvas = document.createElement("canvas");
  const others = [
    { design: options.design, size: "story" },
    { design: "page", size: "normal" },
    { design: "page", size: "story" },
    { design: "night", size: "story" },
  ] as const;
  return (
    others.find((other) =>
      drawQuotePicture(canvas, picture, { ...options, ...other }),
    ) ?? null
  );
}

const bookFont = (weight: number, size: number) =>
  `${String(weight)} ${String(size)}px ${pictureFonts.book}`;
const uiFont = (weight: number, size: number) =>
  `${String(weight)} ${String(size)}px ${pictureFonts.ui}`;

function measureWith(context: Context, font: string) {
  return (text: string) => {
    context.font = font;
    return context.measureText(text).width;
  };
}

function gradient(
  context: Context,
  [x0, y0, x1, y1]: readonly [number, number, number, number],
  stops: readonly Stop[],
): CanvasGradient {
  const result = context.createLinearGradient(x0, y0, x1, y1);
  for (const [offset, colour] of stops) result.addColorStop(offset, colour);
  return result;
}

function glow(
  context: Context,
  [x, y, radius]: readonly [number, number, number],
  stops: readonly Stop[],
): CanvasGradient {
  const result = context.createRadialGradient(x, y, 50, x, y, radius);
  for (const [offset, colour] of stops) result.addColorStop(offset, colour);
  return result;
}

function fill(context: Context, style: string | CanvasGradient, box: Box) {
  context.fillStyle = style;
  context.fillRect(box.x, box.y, box.width, box.height);
}

// `roundRect` is younger than some web views the Android app runs in.
function rounded(context: Context, box: Box, radius: number) {
  const { x, y } = box;
  const right = x + box.width;
  const bottom = y + box.height;
  context.beginPath();
  context.moveTo(x + radius, y);
  context.arcTo(right, y, right, bottom, radius);
  context.arcTo(right, bottom, x, bottom, radius);
  context.arcTo(x, bottom, x, y, radius);
  context.arcTo(x, y, right, y, radius);
  context.closePath();
}

function fitQuote(
  context: Context,
  text: string,
  weight: number,
  box: Readonly<{ width: number; height: number; largest: number }>,
): TextBlock | null {
  return fitText(
    text,
    {
      ...box,
      smallest: SMALLEST,
      lineHeight: (size) => (size > 64 ? 1.25 : 1.45),
    },
    (part, size) => {
      context.font = bookFont(weight, size);
      return context.measureText(part).width;
    },
  );
}

function drawBlock(
  context: Context,
  block: TextBlock,
  x: number,
  top: number,
  font: string,
  align: "left" | "center" = "left",
) {
  context.font = font;
  context.textAlign = align;
  for (const line of block.lines)
    context.fillText(
      line.text,
      x,
      top + line.top + block.lineHeight / 2 + block.size * 0.33,
    );
}

/** The title and below it the author, with the page where it is not elsewhere. */
function credit(
  context: Context,
  picture: QuotePicture,
  width: number,
  withPage: boolean,
) {
  const size = 37;
  const small = 32;
  const title = clampText(
    picture.title,
    width,
    3,
    measureWith(context, bookFont(620, size)),
  );
  const second = clampText(
    [picture.author, withPage ? (picture.page?.text ?? "") : ""]
      .filter((part) => part !== "")
      .join(", "),
    width,
    2,
    measureWith(context, uiFont(450, small)),
  );
  return {
    height: title.length * 46 + second.length * 42,
    draw(
      x: number,
      top: number,
      ink: string,
      soft: string,
      align: "left" | "center" = "left",
    ) {
      context.textAlign = align;
      context.fillStyle = ink;
      context.font = bookFont(620, size);
      for (const [index, line] of title.entries())
        context.fillText(line, x, top + 36 + index * 46);
      context.fillStyle = soft;
      context.font = uiFont(450, small);
      for (const [index, line] of second.entries())
        context.fillText(line, x, top + title.length * 46 + 34 + index * 42);
    },
  };
}

function turtle(
  context: Context,
  x: number,
  y: number,
  width: number,
  colour: string,
  spine?: string,
) {
  context.save();
  context.translate(x, y);
  context.scale(width / brandBox.width, width / brandBox.width);
  context.translate(-brandBox.x, -brandBox.y);
  context.fillStyle = colour;
  context.fill(new Path2D(brandBody), "evenodd");
  if (spine === undefined) context.globalAlpha *= 0.62;
  else context.fillStyle = spine;
  context.fill(new Path2D(brandSpine));
  context.restore();
}

const NAME = "Legivum";
const NAME_FONT = bookFont(560, 30);

function brandName(context: Context, right: number, y: number, colour: string) {
  context.font = NAME_FONT;
  context.fillStyle = colour;
  context.textAlign = "right";
  context.fillText(NAME, right, y);
}

function brandMark(
  context: Context,
  x: number,
  y: number,
  colour: string,
  align: "left" | "center" = "left",
) {
  context.font = NAME_FONT;
  const width = 74 + context.measureText(NAME).width;
  const left = align === "left" ? x : x - width / 2;
  turtle(context, left, y - 29, 62, colour);
  context.fillStyle = colour;
  context.textAlign = "left";
  context.fillText(NAME, left + 74, y);
}

// The quote where it stands in the book: on a page, with the page's number.
const drawPage: Draw = (context, height, picture, { size, mark }) => {
  const ink = "#1a2320";
  const story = size === "story";
  const all = { x: 0, y: 0, width: WIDTH, height };
  fill(context, "#f8f9f6", all);
  fill(
    context,
    gradient(
      context,
      [0, 0, WIDTH, 0],
      [
        [0, "rgb(26 35 32 / 34%)"],
        [0.025, "rgb(26 35 32 / 17%)"],
        [0.09, "rgb(26 35 32 / 5%)"],
        [0.2, "rgb(26 35 32 / 0%)"],
      ],
    ),
    all,
  );
  // The edges of the pages behind this one.
  for (let index = 0; index < 7; index++)
    fill(context, index % 2 === 0 ? "#cdd3cc" : "#e2e5e0", {
      x: WIDTH - 28 + index * 4,
      y: 0,
      width: 4,
      height,
    });

  const ribbon = { x: WIDTH - 190, width: 46, end: story ? 300 : 180 };
  context.beginPath();
  context.moveTo(ribbon.x, 0);
  context.lineTo(ribbon.x + ribbon.width, 0);
  context.lineTo(ribbon.x + ribbon.width, ribbon.end);
  context.lineTo(ribbon.x + ribbon.width / 2, ribbon.end - 24);
  context.lineTo(ribbon.x, ribbon.end);
  context.closePath();
  context.fillStyle = picture.binding.cloth;
  context.fill();
  context.fillStyle = gradient(
    context,
    [ribbon.x, 0, ribbon.x + ribbon.width, 0],
    [
      [0, "rgb(0 0 0 / 18%)"],
      [0.3, "rgb(255 255 255 / 10%)"],
      [1, "rgb(0 0 0 / 12%)"],
    ],
  );
  context.fill();

  const x = 140;
  const width = WIDTH - x - 120;
  const foot = height - (story ? 150 : 78);
  const below = credit(context, picture, width, false);
  const top = ribbon.end + 50;
  const room = foot - 90 - below.height - 60 - top;
  const quote = fitQuote(context, picture.quote, 400, {
    width,
    height: room,
    largest: 104,
  });
  if (quote === null) return false;
  const start = top + (room - quote.height) * 0.42;
  context.fillStyle = ink;
  drawBlock(context, quote, x, start, bookFont(400, quote.size));
  below.draw(x, start + quote.height + 60, ink, "#535e59");
  if (mark) brandMark(context, x, foot, "#1e5a48");
  if (picture.page !== null) {
    context.fillStyle = ink;
    context.font = bookFont(420, 36);
    context.textAlign = "right";
    context.fillText(picture.page.number, WIDTH - 120, foot);
  }
  return true;
};

// The book's own binding, lettered with the quote instead of the title.
const drawBinding: Draw = (context, height, picture, { size, mark }) => {
  const { cloth, foil } = picture.binding;
  const all = { x: 0, y: 0, width: WIDTH, height };
  fill(context, cloth, all);
  // The threads differ a little, and the same way every time.
  let state = 7;
  const chance = () => {
    state = (state * 16_807) % 2_147_483_647;
    return state / 2_147_483_647;
  };
  for (let y = 0; y < height; y += 4)
    fill(context, `rgb(0 0 0 / ${(2.5 + chance() * 4).toFixed(1)}%)`, {
      ...all,
      y,
      height: 1.6,
    });
  for (let x = 0; x < WIDTH; x += 4)
    fill(context, `rgb(255 255 255 / ${(1.5 + chance() * 3.5).toFixed(1)}%)`, {
      ...all,
      x,
      width: 1.4,
    });
  fill(
    context,
    gradient(
      context,
      [0, 0, 96, 0],
      [
        [0, "rgb(0 0 0 / 38%)"],
        [0.45, "rgb(255 255 255 / 10%)"],
        [0.8, "rgb(0 0 0 / 22%)"],
        [1, "rgb(0 0 0 / 0%)"],
      ],
    ),
    { ...all, width: 96 },
  );
  fill(
    context,
    glow(
      context,
      [WIDTH * 0.6, height * 0.38, height * 0.8],
      [
        [0, "rgb(255 255 255 / 9%)"],
        [1, "rgb(0 0 0 / 18%)"],
      ],
    ),
    all,
  );

  const frame = { x: 148, y: 56, width: WIDTH - 204, height: height - 112 };
  context.strokeStyle = foil;
  context.globalAlpha = 0.85;
  context.lineWidth = 5;
  context.strokeRect(frame.x, frame.y, frame.width, frame.height);
  context.lineWidth = 1.8;
  context.strokeRect(
    frame.x + 15,
    frame.y + 15,
    frame.width - 30,
    frame.height - 30,
  );
  context.globalAlpha = 1;

  const story = size === "story";
  const centre = frame.x + frame.width / 2;
  const width = frame.width - 150;
  const foot = frame.y + frame.height - (story ? 110 : 44);
  const below = credit(context, picture, width, true);
  const creditTop = foot - (mark ? 60 : 10) - below.height;
  const top = frame.y + (story ? 190 : 76);
  const room = creditTop - 66 - top;
  const quote = fitQuote(context, picture.quote, 540, {
    width,
    height: room,
    largest: 88,
  });
  if (quote === null) return false;
  context.fillStyle = foil;
  const many = quote.lines.length > 8;
  drawBlock(
    context,
    quote,
    many ? centre - width / 2 : centre,
    top + (room - quote.height) / 2,
    bookFont(540, quote.size),
    many ? "left" : "center",
  );
  fill(context, foil, {
    x: centre - 45,
    y: creditTop - 30,
    width: 90,
    height: 3,
  });
  below.draw(centre, creditTop, foil, foil, "center");
  if (mark) brandMark(context, centre, foot, foil, "center");
  return true;
};

// The other books: width and height as parts of the book's own height.
const row = [
  [0.155, 0.93],
  [0.11, 0.84],
  [0.195, 0.98],
  [0.125, 0.88],
  [0.14, 0.8],
  [0.1, 0.91],
  [0.21, 0.96],
  [0.12, 0.86],
  [0.15, 0.94],
  [0.175, 0.9],
] as const;

function drawSpine(context: Context, box: Box, colours: Cloth, kind: number) {
  const { x, y, width, height } = box;
  rounded(context, box, 4);
  context.fillStyle = colours.cloth;
  context.fill();
  context.fillStyle = gradient(
    context,
    [x, 0, x + width, 0],
    [
      [0, "rgb(0 0 0 / 24%)"],
      [0.3, "rgb(255 255 255 / 12%)"],
      [0.6, "rgb(0 0 0 / 0%)"],
      [1, "rgb(0 0 0 / 24%)"],
    ],
  );
  context.fill();
  context.globalAlpha = 0.65;
  for (const line of [18, 26, height - 30, height - 22])
    fill(context, colours.foil, { x, y: y + line, width, height: 2 });
  // Where a title would be; it names no book.
  context.globalAlpha = 0.8;
  fill(
    context,
    colours.foil,
    kind % 3 === 2
      ? {
          x: x + width / 4,
          y: y + height * 0.2,
          width: width / 2,
          height: height * 0.16,
        }
      : {
          x: x + width / 2 - 2,
          y: y + height * 0.18,
          width: 4,
          height: height * (0.32 + kind * 0.015),
        },
  );
  context.globalAlpha = 1;
}

/** The book's front, in the four layouts of `.cover` in app/styles.css. */
function drawCover(
  context: Context,
  box: Box,
  { binding, title, author }: QuotePicture,
  photo: ImageBitmap | null,
) {
  const { x, y, width, height } = box;
  context.save();
  context.shadowColor = "rgb(16 26 22 / 45%)";
  context.shadowBlur = 30;
  context.shadowOffsetY = 10;
  rounded(context, box, 6);
  context.fillStyle = binding.cloth;
  context.fill();
  context.restore();
  context.save();
  rounded(context, box, 6);
  context.clip();
  if (photo !== null) {
    // The whole box is covered; what is too much is cut at the sides.
    const scale = Math.max(width / photo.width, height / photo.height);
    const w = photo.width * scale;
    const h = photo.height * scale;
    context.drawImage(photo, x + (width - w) / 2, y + (height - h) / 2, w, h);
    context.restore();
    return;
  }
  const { style, cloth, foil } = binding;
  const left = style === "classic" || style === "band";
  const centred = left;
  const inner = {
    x: x + width * (style === "band" ? 0.14 : 0.19),
    width: width * (style === "band" ? 0.79 : left ? 0.68 : 0.7),
  };
  const at = centred ? inner.x + inner.width / 2 : inner.x;
  const align = centred ? "center" : "left";
  const face = style === "minimal" ? pictureFonts.ui : pictureFonts.book;
  const weight = style === "minimal" ? 760 : 620;
  const font = (size: number) => `${String(weight)} ${String(size)}px ${face}`;
  const largest = Math.round(width * 0.13);
  const smallest = Math.round(width * 0.06);
  const wanted = {
    width: inner.width,
    height: height * 0.5,
    largest,
    smallest,
    lineHeight: () => 1.18,
  };
  const measure = (text: string, size: number) => {
    context.font = font(size);
    return context.measureText(text).width;
  };
  const words =
    fitText(title, wanted, measure) ??
    fitText(
      clampText(title, inner.width, 5, (text) => measure(text, smallest)).join(
        " ",
      ),
      { ...wanted, height },
      measure,
    );
  const writer = clampText(
    author,
    inner.width,
    2,
    measureWith(context, uiFont(600, width * 0.068)),
  );

  fill(
    context,
    gradient(
      context,
      [x, 0, x + width * 0.08, 0],
      [
        [0, "rgb(0 0 0 / 30%)"],
        [0.45, "rgb(255 255 255 / 12%)"],
        [1, "rgb(0 0 0 / 14%)"],
      ],
    ),
    { ...box, width: width * 0.08 },
  );
  let titleTop = y + height * 0.13;
  const space = height * 0.52 - (words?.height ?? 0);
  context.fillStyle = foil;
  if (style === "classic") {
    context.strokeStyle = foil;
    context.globalAlpha = 0.6;
    context.lineWidth = 2;
    context.strokeRect(
      x + width * 0.13,
      y + height * 0.06,
      width * 0.79,
      height * 0.88,
    );
    context.globalAlpha = 1;
    titleTop += space / 2;
  } else if (style === "band") {
    titleTop += space / 2;
    fill(context, foil, {
      x: x + width * 0.07,
      y: titleTop - width * 0.08,
      width: width * 0.93,
      height: (words?.height ?? 0) + width * 0.16,
    });
  } else if (style === "rules") {
    for (const line of [0.08, 0.92])
      fill(context, foil, {
        x: inner.x,
        y: y + height * line,
        width: inner.width,
        height: 4,
      });
  } else {
    fill(context, foil, {
      x: inner.x,
      y: y + height * 0.1,
      width: inner.width * 0.3,
      height: width * 0.025,
    });
    // This layout names the author first.
    titleTop = y + height * 0.88 - (words?.height ?? 0);
  }
  context.fillStyle = style === "band" ? cloth : foil;
  if (words !== null)
    drawBlock(context, words, at, titleTop, font(words.size), align);
  context.fillStyle = foil;
  context.font = uiFont(600, width * 0.068);
  context.textAlign = align;
  const line = width * 0.085;
  const first =
    style === "minimal"
      ? y + height * 0.19
      : y + height * 0.87 - (writer.length - 1) * line;
  for (const [index, text] of writer.entries())
    context.fillText(text, at, first + index * line);
  context.restore();
}

// The book on a shelf, its front to the room, and the turtle beside it.
const drawShelf: Draw = (context, height, picture, { size, mark, photo }) => {
  const ink = "#14322a";
  const story = size === "story";
  const long = picture.quote.length > 320;
  const all = { x: 0, y: 0, width: WIDTH, height };
  fill(context, "#d3e4db", all);
  fill(
    context,
    gradient(
      context,
      [0, 0, 0, height],
      [
        [0, "rgb(255 255 255 / 35%)"],
        [0.6, "rgb(255 255 255 / 0%)"],
        [1, "rgb(20 50 42 / 16%)"],
      ],
    ),
    all,
  );
  const floor = height - (story ? 230 : 112);
  const tall = story ? 500 : long ? 300 : 400;
  fill(context, "#c9c1b2", { ...all, y: floor, height: 30 });
  fill(context, "#a89f8e", { ...all, y: floor + 30, height: 12 });
  fill(
    context,
    gradient(
      context,
      [0, floor + 42, 0, floor + 95],
      [
        [0, "rgb(20 50 42 / 30%)"],
        [1, "rgb(20 50 42 / 0%)"],
      ],
    ),
    { ...all, y: floor + 42, height: 60 },
  );

  const cover = {
    x: 128,
    y: floor - tall,
    width: (tall * 2) / 3,
    height: tall,
  };
  const others = picture.neighbours.filter(
    ({ cloth }) => cloth !== picture.binding.cloth,
  );
  const spineAt = (index: number) => {
    const [width, part] = row[index % row.length] ?? row[0];
    return { width: width * tall, height: part * tall };
  };
  const place = (index: number, x: number) => {
    const spine = spineAt(index);
    const colours = others[index % others.length];
    if (colours !== undefined)
      drawSpine(
        context,
        { ...spine, x, y: floor - spine.height },
        colours,
        index,
      );
    return spine.width;
  };
  let left = cover.x - 14;
  for (const index of [7, 9]) {
    left -= spineAt(index).width;
    place(index, left);
    left -= 3;
  }
  // The row ends before the turtle, or runs out of the picture without it.
  const turtleWidth = long && !story ? 190 : 230;
  const end = mark ? WIDTH - turtleWidth - 84 : WIDTH + 200;
  let right = cover.x + cover.width + 14;
  for (let index = 0; right + spineAt(index).width < end; index++)
    right += place(index, right) + 3;
  if (mark) {
    turtle(
      context,
      WIDTH - turtleWidth - 48,
      floor - (turtleWidth * brandBox.height) / brandBox.width + 1,
      turtleWidth,
      "#1e5a48",
    );
    brandName(context, WIDTH - 56, height - (story ? 110 : 26), ink);
  }
  drawCover(context, cover, picture, photo);

  const x = 96;
  const width = WIDTH - 2 * x;
  const below = credit(context, picture, width, true);
  const top = story ? 230 : 88;
  const room = cover.y - (story ? 100 : 56) - below.height - 44 - top;
  const quote = fitQuote(context, picture.quote, 480, {
    width,
    height: room,
    largest: 104,
  });
  if (quote === null) return false;
  const start = top + (story ? (room - quote.height) * 0.45 : 0);
  context.fillStyle = ink;
  drawBlock(context, quote, x, start, bookFont(480, quote.size));
  below.draw(x, start + quote.height + 44, ink, "#35564a");
  return true;
};

// Dark, with the turtle asleep and one lit book in its shell.
const drawNight: Draw = (context, height, picture, { size, mark }) => {
  const ink = "#e6ebe7";
  const story = size === "story";
  const long = picture.quote.length > 320;
  const all = { x: 0, y: 0, width: WIDTH, height };
  fill(context, "#141917", all);
  const width = WIDTH * (long && !story ? 0.7 : 0.98);
  const tall = (width * brandBox.height) / brandBox.width;
  const y = height - tall * (story ? 1.12 : 0.8);
  fill(
    context,
    glow(
      context,
      [WIDTH / 2, y + tall / 2, WIDTH * 0.95],
      [
        [0, "rgb(134 201 174 / 17%)"],
        [1, "rgb(134 201 174 / 0%)"],
      ],
    ),
    all,
  );
  turtle(context, WIDTH * 0.95 - width, y, width, "#1f3d33", "#e8bb57");
  if (mark) brandName(context, WIDTH - 54, height - 46, ink);

  const x = 96;
  const textWidth = WIDTH - 2 * x;
  const below = credit(context, picture, textWidth, true);
  const top = story ? 220 : 92;
  const quote = fitQuote(context, picture.quote, 380, {
    width: textWidth,
    height: y - 56 - below.height - 48 - top,
    largest: 100,
  });
  if (quote === null) return false;
  context.fillStyle = ink;
  drawBlock(context, quote, x, top, bookFont(380, quote.size));
  below.draw(x, top + quote.height + 48, ink, "#a0aca6");
  return true;
};

const designs: Readonly<Record<PictureDesign, Draw>> = {
  shelf: drawShelf,
  page: drawPage,
  binding: drawBinding,
  night: drawNight,
};
