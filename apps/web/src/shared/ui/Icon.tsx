// A small, stroke-based icon set drawn on a 24 × 24 grid. Icons are always
// decorative: the control that contains one carries the accessible name.
const paths = {
  plus: "M12 5v14M5 12h14",
  minus: "M5 12h14",
  more: "M5 12h.01M12 12h.01M19 12h.01",
  grip: "M9 6h.01M9 12h.01M9 18h.01M15 6h.01M15 12h.01M15 18h.01",
  list: "M9 6h11M9 12h11M9 18h11M4.5 6h.01M4.5 12h.01M4.5 18h.01",
  arrowUp: "M12 19V5M6 11l6-6 6 6",
  arrowDown: "M12 5v14M6 13l6 6 6-6",
  toTop: "M5 4h14M12 20V8M6.5 13.5 12 8l5.5 5.5",
  toBottom: "M5 20h14M12 4v12M6.5 10.5 12 16l5.5-5.5",
  search: "M11 4a7 7 0 1 0 0 14a7 7 0 1 0 0-14zM20 20l-4-4",
  close: "M6 6l12 12M18 6 6 18",
  check: "M5 12.5l4.5 4.5L19 7",
  chevronRight: "M9 6l6 6-6 6",
  home: "M4 11l8-7 8 7M6 9.5V20h12V9.5",
  library: "M4 20h16M6.5 4v13M10.5 4v13M14.5 5.5l3.5 11.5",
  bookmark: "M7 4h10v16l-5-4-5 4z",
  book: "M5 5.5A1.5 1.5 0 0 1 6.5 4H19v13H6.5A1.5 1.5 0 0 0 5 18.5zM5 18.5A1.5 1.5 0 0 0 6.5 20H19v-3",
  grid: "M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z",
  shelf: "M3 20h18M6 18V6M10 18V4M14 18V8M17 18.2l-1.8-10",
  headphones: "M4 16v-4a8 8 0 0 1 16 0v4M4 15h3v5H4zM17 15h3v5h-3z",
  tablet:
    "M7 3h10a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM11 18h2",
  scan: "M4 8V5h3M17 5h3v3M20 16v3h-3M7 19H4v-3M8 8v8M11 8v8M14 8v8M17 8v8",
  camera: "M4 8h3l2-3h6l2 3h3v11H4zM12 16.5a3 3 0 1 0 0-6a3 3 0 1 0 0 6z",
  pencil: "M4 20h4L19 9l-4-4L4 16zM13 7l4 4",
  image: "M4 5h16v14H4zM4 16l5-5 4 4 3-3 4 4M15 9h.01",
  archive: "M4 5h16v4H4zM6 9v10h12V9M10 13h4",
  restore: "M4 12a8 8 0 1 0 2.3-5.7M4 4v5h5",
  user: "M12 12a4 4 0 1 0 0-8a4 4 0 1 0 0 8zM4 21a8 8 0 0 1 16 0",
  users:
    "M9 11a3.5 3.5 0 1 0 0-7a3.5 3.5 0 1 0 0 7zM3 20a6 6 0 0 1 12 0M16 4.5a3.5 3.5 0 0 1 0 6.5M18 14a6 6 0 0 1 3 6",
  logout: "M15 4h4v16h-4M10 8l-4 4 4 4M6 12h11",
  globe:
    "M12 21a9 9 0 1 0 0-18a9 9 0 1 0 0 18zM3 12h18M12 3c3 3.5 3 14.5 0 18M12 3c-3 3.5-3 14.5 0 18",
  sync: "M4 12a8 8 0 0 1 13.7-5.6L20 9M20 4v5h-5M20 12a8 8 0 0 1-13.7 5.6L4 15M4 20v-5h5",
  offline:
    "M3 3l18 18M8.5 16.4a5 5 0 0 1 7 0M5 12.9a10 10 0 0 1 5.2-2.7M14 10.3a10 10 0 0 1 5 2.6M2 9.4a15 15 0 0 1 4.3-2.8M10 5.5A15 15 0 0 1 22 9.4M12 20h.01",
  share: "M12 4v11M7.5 8.5 12 4l4.5 4.5M5 14v6h14v-6",
  key: "M8 11a4 4 0 1 0 0 8a4 4 0 1 0 0-8zM11 12l9-9M16 7l3 3",
  tag: "M4 4h8l8 8-8 8-8-8zM8 8h.01",
  edit: "M4 6h9M4 12h6M4 18h5M14 19l7-7-3-3-7 7v3z",
} as const;

export type IconName = keyof typeof paths;

export function Icon({
  name,
  size = 20,
  className,
}: Readonly<{ name: IconName; size?: number; className?: string }>) {
  return (
    <svg
      aria-hidden
      focusable="false"
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth={name === "more" || name === "grip" ? 3 : 1.75}
      strokeLinecap="round"
      strokeLinejoin="round"
      className={className}
    >
      <path d={paths[name]} />
    </svg>
  );
}
