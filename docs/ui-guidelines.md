# Web UI guidelines

These rules apply to `apps/web`. They describe the target for every screen.
Screens that predate this guide do not all follow it yet: when a change touches
a screen, move that screen toward these rules within the change's scope instead
of starting an unrelated rewrite.

The accessibility floor in [AGENTS.md](../AGENTS.md) (WCAG 2.2 AA, keyboard
access) and the visual evidence rules there still apply in full.

## Design system

The interface is quiet and neutral so the books carry the colour. Saturated
surfaces are reserved for covers, generated cloth bindings and the one brand
green that marks primary actions, the current place and focus.

### Tokens

`shared/ui/theme.css` defines every colour, shadow and spacing token. Use the
Tailwind names (`bg-surface`, `text-muted`, `border-line`, …) or the CSS
variables; never raw colour values in components.

| Token                                   | Use                                                               |
| --------------------------------------- | ----------------------------------------------------------------- |
| `canvas`                                | Page background                                                   |
| `surface`                               | Panels, inputs, menus, dialogs                                    |
| `raised`                                | The selected segment of a segmented control                       |
| `sunken`                                | Segmented-control tracks, hovered menu items, neutral markers     |
| `ink`, `muted`                          | Body text and secondary text (both meet WCAG AA on every surface) |
| `line`, `line-strong`                   | Dividers and control borders                                      |
| `brand`, `brand-soft`, `brand-contrast` | Primary actions, current location, focus, positive markers        |
| `danger`, `warn` (+ `-soft`)            | Destructive actions and errors; offline and attention notices     |
| `cloth-0` … `cloth-9`                   | Generated book bindings (`--cloth`, `--foil`)                     |

Dark tokens apply with the system preference, unless the reader chose a theme
in the account menu (`data-theme` on `<html>`). Any element can opt into dark
tokens with `data-theme="dark"`, which is how stories render dark states.

### Type

There are two voices, and each has one job:

- **The books' voice** is Literata (`.serif`): book titles, library names,
  cover and spine lettering.
- **The interface's voice** is Atkinson Hyperlegible Next: everything else,
  including page titles that name a screen ("Reading", "Search").

The scale is `.t-title` (page titles), `.t-h2` (sections), `.t-h3` (panels and
groups), body text at 1rem, `.t-small` and `.t-caption`. Do not set ad-hoc
`text-2xl`/`font-display` headings.

### Components

Shared building blocks live in `apps/web/src/shared/ui`:

| Component                                   | Use                                                                                       |
| ------------------------------------------- | ----------------------------------------------------------------------------------------- |
| `PageHeader`, `Breadcrumbs`                 | Every page's title, trail and page-level actions                                          |
| `Menu`, `MenuItem`, `MenuLink`, `MenuLabel` | Secondary actions behind one button (native popover, arrow-key navigation)                |
| `Dialog`                                    | Forms that add or edit something (native modal dialog; a bottom sheet on phones)          |
| `ToastProvider`, `useToast`                 | Confirming an action taken in place; pass `urgent` for failures the reader must act on    |
| `BookCover`, `bookCloth`                    | Covers with a generated binding, reading ribbon, read seal and format badge; shelf spines |
| `Icon`                                      | The stroke icon set; icons are always decorative                                          |
| `Hint` | An icon that explains itself in a few words when it is touched |
| `BrandMark`                                 | The turtle logo in `currentColor`; decorative. Logo files are in `apps/web/brand`         |

CSS components in `app/styles.css` cover the rest: `.btn` (`--primary`,
`--secondary`, `--ghost`, `--danger`, `--sm`, `--icon`, `--block`), `.field`,
`.field__label`, `.input`, `.panel`, `.notice` (`--warn`, `--error`,
`--success`), `.empty`, `.marker`, `.segmented`, `.item-list`/`.item-row`,
`.book-grid`/`.book-card`, `.shelf`/`.spine`, `.facts` and `.page`
(`--medium`, `--narrow`).

### Motion

Motion answers an action: a dialog or toast slides in, a spine lifts on hover.
Animate movement only, never opacity from zero, so content is visible from
the first frame. `prefers-reduced-motion` turns all of it off.

## Styling architecture

Tailwind v4 places its utilities in `@layer utilities`. Any rule outside a
cascade layer beats every layered rule regardless of specificity, so an
unlayered rule silently disables the utilities it overlaps.

- Put element and universal selectors in `@layer base` and shared component
  classes (`.button-primary`, `.page-header`, `.editor-panel`, …) in
  `@layer components`. Do not add unlayered rules to `app/styles.css`.
- Do not reset `font` on form controls; Tailwind's preflight already makes
  them inherit. A `font: inherit` outside a layer overrides every `text-*`,
  `font-*` and `leading-*` utility on buttons and inputs.
- Use the tokens from `shared/ui/theme.css` (`bg-paper`, `text-muted`,
  `border-line`, …). Do not introduce raw colour values in components.
- When a utility appears to have no effect, check the computed style in the
  browser before adding `!important` or a more specific selector.

## Controls

- Use the `.btn` classes for every button and button-like link. Do not
  rebuild buttons from utility strings.
- Use one button shape across the product. Pills and rectangles must not mix
  on the same screen. A view has at most one primary button.
- Touch targets are at least 44 px on coarse pointers. On fine pointers,
  compact controls may be smaller; scope the larger size with
  `@media (pointer: coarse)` instead of applying it everywhere.
- A button label is a short verb phrase that says what happens ("Start
  reading", "Save changes"). Keep the same name through the flow, so the
  resulting status says "Saved", not something else.
- Navigation items are nouns ("Libraries", "Reading", "Search"), not commands.

## Collections and cards

A collection is for recognising and choosing items. Management belongs on the
item's own page.

- A card is one link to the item's detail page. Do not add a second link to
  the same destination.
- Show at most one inline action on a card, and only when it is the most
  frequent action for that collection. Put other actions on the detail page
  or in a single overflow menu.
- Show each attribute once, in one encoding. If format is conveyed by a
  badge, do not also convey it through cover colour and a text line.
- Keep grid metadata to what helps recognition (title, author, reading
  state). Identifiers such as ISBN belong on the detail page.
- Show state (currently reading, finished, shared) as a compact marker on the
  item, not as a separate button row.
- An action started from a collection must not navigate away from it unless
  the user needs the next screen to continue. Confirm in place instead.
- Card rows must stay aligned: variable metadata must not push some cards'
  content lower than their neighbours'.

## Forms and adding content

- Do not nest a `<form>` inside another form; give a separate form its own
  element and connect outside buttons with the `form` attribute.
- Do not keep a create or add form permanently open beside or above the
  collection it adds to. Open it on demand (a dialog, a sheet, or its own
  route) so the collection is the first thing on the page, especially on
  narrow viewports.
- Offer one entry point per task. When there are several ways to add a book,
  present them as choices inside that one entry point instead of separate
  panels or pages that duplicate each other.
- Do not show a field that is disabled because another field determines it.
  Hide it, or derive the value and show it as text.
- Size inputs to their expected content: a page number or year does not need
  a full-width field.

## Page structure and typography

- Use the large display title only on the home screen. Inner pages use a
  title that leaves the page's primary content visible in the first viewport
  at 390 × 844.
- Do not put a label above a heading that repeats the heading
  ("Current position" over "Current progress"). Add a label only when it
  carries information the heading does not.
- Show where the user is with the page title and a breadcrumb, not with
  "Back to …" buttons next to the main actions.
- A page title derived from data (for example a library name) must survive
  a reload or a direct visit, not only navigation with router state.
- Headings that may contain Turkish capitals with diacritics (İ, Ö, Ü, Ç, Ş,
  Ğ) need enough line height and spacing that the marks do not collide with
  the line or element above. Test with a title such as "İnce Memed".
- Do not break words at arbitrary letters. Prefer `hyphens: auto` with the
  correct `lang` over `overflow-wrap: anywhere` for titles; reserve
  `anywhere` for unbreakable strings such as URLs and identifiers.
- Use the same label for the same concept on every screen ("E-book"
  everywhere, not "EBOOK" in one place and "E-BOOK" in another). Avoid
  all-caps labels.

## Feedback and privacy

- A failure that leaves the reader in a different state than they expect
  (for example a sign-out that did not complete) is announced as an alert
  (`useToast` with `urgent`), not a polite status.
- Say nothing about work the app does by itself. Offline changes are sent
  quietly; a notice is for what the reader has to decide or would otherwise
  get wrong.
- Use `LoadFailure` or `PartFailure` (from `offline`) for what did not load.
  They say that a connection is needed when there is none, and offer to try
  again only when the server could be asked.
- When access to data ends (offline access expires, permission is removed),
  stop showing names that reveal what the data was, such as the library name.

## Language

The product ships English and Turkish. Turkish strings are often 30–50 %
longer.

- Check every new or changed screen in Turkish at the narrow viewport.
- A label must not wrap inside a button at the narrow viewport. Shorten the
  label or change the layout; do not shrink the type.
- No page may scroll sideways at 360 px. The `legivum-run` walkthrough fails a
  screen that does.
- Role names, formats and other enumerations shown to readers come from the
  translation files, never from API values printed as-is.

## Visual evidence

In addition to the states AGENTS.md requires (narrow and wide, light and dark,
loading, empty, error, offline, permission), check a UI change against the
running application with realistic data: at least eight books, long titles,
Turkish titles with diacritics, translators, and each format. Storybook
states complement this check; they do not replace it, because the real
application composes components, permissions and data in ways a story does
not.
