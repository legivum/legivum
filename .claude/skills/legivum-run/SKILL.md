---
name: legivum-run
description: Launch the real Legivum application (backend, database and web UI) in an isolated Docker review stack, sign in, seed realistic books, and capture screenshots of every main screen at wide and narrow widths, light and dark, English and Turkish. Use this whenever you need to see Legivum running, check a UI change in the real app rather than Storybook, reproduce a UI bug, collect visual evidence for a change, or review the interface — even if the user only says "run it", "show me", "take screenshots", or "check how it looks". Never use the default `legivum` compose project: it may hold somebody's own library.
---

# Running Legivum for review

The real application composes permissions, data and components in ways
Storybook stories do not, so UI work is judged here. This skill starts a
disposable stack beside any stack that already runs and never touches it.

## Safety: the `legivum` project may hold somebody's own library

`compose.yaml` declares `name: legivum`. Running `docker compose up`, `down`
or `down --volumes` from the repository root without `-p` acts on that project,
and an installed Legivum uses the same name. Always go through
`scripts/review-stack.sh`, which:

- uses a project whose name must contain `review` (default
  `legivum-uireview`) and refuses anything else;
- checks that Compose resolved that project name before `up` or `reset`;
- keeps its config and secrets outside the repository in
  `~/.cache/legivum-review/<project>/`, so nothing is added to the working
  tree;
- serves on loopback port 8091 so it does not collide with port 8080.

Do not stop, restart, or remove containers or volumes whose names start with
`legivum-` or `legivum_` without `review` in them. Use a real library only when
its owner asks for it and confirms, and never run migrations from a newer image
against its volume.

## Steps

All commands run from the repository root.

1. **Build the image from the current source** (a few minutes; run it in the
   background). Rebuild after changing frontend or backend code, since the
   stack serves the built image, not a dev server.

   ```bash
   .claude/skills/legivum-run/scripts/review-stack.sh build
   ```

2. **Start the stack.** It prints `ready http://127.0.0.1:8091` once the
   health check passes.

   ```bash
   .claude/skills/legivum-run/scripts/review-stack.sh up
   ```

3. **First run only — get a setup link.** It is single-use and expires after
   15 minutes. A `libgssapi_krb5` warning from the admin container is
   harmless.

   ```bash
   .claude/skills/legivum-run/scripts/review-stack.sh setup-link
   ```

4. **Walk the app.** The script signs in (creating the administrator when
   given `--setup-url`), creates "Review library", seeds eight realistic
   books when it has fewer, ensures one reading exists, and screenshots home,
   libraries, books, copy detail, intake, invitations, reading, reading
   detail and search.

   ```bash
   node .claude/skills/legivum-run/scripts/walk.mjs --out <scratch-dir> [--setup-url <link>]
   ```

   The default matrix is wide/light/English, narrow/light/Turkish, and the
   books page in wide/dark. Add `--full` for wide and narrow × light, dark ×
   English, Turkish. Use `--only books,copy` to limit screens. Output goes
   to the scratch directory; `index.md` there lists every file and any
   failure, and failed steps are saved as `*-FAIL.png`.

5. **Look at the screenshots.** A passing script only proves the pages
   loaded. Open the images and judge them; check page heights too, since a
   very tall narrow page usually means something is in the way of the
   content.

6. **Leave the stack running** if more review follows. Stop it with `down`
   (keeps data) or wipe it with `reset` (deletes only the review project's
   volumes).

## Driving the UI yourself

For a flow the script does not cover, write a Playwright script that loads
`@playwright/test` from `apps/web` (as `walk.mjs` does with `createRequire`)
and reuses the session saved at `<out>/.session.json` as `storageState`.
Things that tripped earlier runs:

- Books are added from the library's "Add book" menu: "Type the details"
  opens a dialog with the form, and the dialog stays open after each book.
  The dialog's submit button is also named "Add book", so scope it to the
  dialog.
- Per-book actions ("Start reading", "Edit details", "Change cover", "Share
  with catalog") sit behind each card's "Actions for <title>" button.
  "Start reading" stays on the shelf and offers "Open reading" in a toast.
- `#book-medium` exists only while the format is Audiobook.
- Intake methods are tabs ("Barcode or ISBN", "Photos", "Type it",
  "Catalog"); a hidden tab's form is not interactive.
- Language and theme are in the account menu ("Account"); signed-out screens
  have a "Language" button instead. The interface language can also be set
  with `localStorage["legivum.language"]` (`en` or `tr`) in an init script,
  the cover/shelf view with `localStorage["legivum.libraryView"]`.
- Search reads its query from `?q=`.
- The walkthrough fails any screen that scrolls sideways; check the
  `*-FAIL.png` it saves.

## Android over USB

The review stack enables the Host's loopback OAuth seam, so the Android app
can sign in to it over USB without exposing the server on the network:

1. Build the APK with JDK 21 (`JAVA_HOME=/usr/lib/jvm/java-21-openjdk-amd64`,
   `ANDROID_HOME=$HOME/Android/Sdk`, then `corepack pnpm run
   android:build:debug` in `apps/web`).
2. Install with `adb install -r` so the app keeps its data; never uninstall
   without asking: the app may hold unsent changes for its owner's server.
3. `adb reverse tcp:8091 tcp:8091`, then point the app at
   `http://127.0.0.1:8091` ("Use another instance").
4. After installing over an older build, launch the app twice: the old service
   worker serves the previous bundle on the first launch.
