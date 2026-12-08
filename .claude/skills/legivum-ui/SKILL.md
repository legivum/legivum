---
name: legivum-ui
description: Guide for designing, changing or reviewing anything in the Legivum web interface (apps/web) — book shelves and cards, buttons, forms, page headers, dialogs, navigation, typography, Turkish/English copy, styling and Tailwind classes. Use it before editing any .tsx or .css under apps/web that affects what users see, when the user asks for a UI/UX review or redesign, complains that something looks too big, cluttered or inconsistent, or wants a screen to be easier to use. It points to the repository's UI rules and gives the check-before-and-after procedure.
---

# Legivum UI work

The rules live in the repository, not here, so every contributor and agent
reads the same text: **read `docs/ui-guidelines.md` first.** This skill adds
the working procedure around those rules.

## Before changing anything

1. Read `docs/ui-guidelines.md` and the AGENTS.md sections on frontend work
   and visual evidence.
2. See the current state in the real app with the `legivum-run` skill
   (`--only` the affected screens, plus Turkish narrow). Note what is wrong
   in the screenshots before reading code; it keeps the change aimed at what
   users see.
3. Find the components involved. Most screens are under
   `apps/web/src/modules/<module>/routes/`; shared styles are
   `apps/web/src/app/styles.css` and tokens `apps/web/src/shared/ui/theme.css`.
   Strings are in `apps/web/src/shared/i18n/resources.ts` (English and
   Turkish side by side; change both).

## While changing

- Stay within the change's scope. When a touched screen breaks a guideline,
  fix it there; record other violations for the user instead of fixing the
  whole app in one change.
- If a utility class seems to have no effect, measure the computed style in
  the browser before working around it. Unlayered CSS in `styles.css` beats
  every Tailwind utility; the fix is moving that rule into a layer.
- Product behaviour is not yours to invent (AGENTS.md). Moving an action
  into a menu or a form into a dialog is a design change: describe it and
  get the user's agreement when the request did not already ask for it.
- Keep Storybook stories in step with the component's states (loading,
  empty, error, offline, permission); update the story when the layout
  changes.

## After changing

1. Rebuild and walk again with `legivum-run` (`build`, `up`, then `walk.mjs`
   with `--full` for the affected screens). Compare against the earlier
   screenshots and look at both.
2. Check against the guideline list that matters most for review:
   - Is the collection the first thing on the page at 390 px wide?
   - How many visible controls does one card have? (Target: at most one.)
   - Does any label wrap inside a button in Turkish at the narrow width?
   - Do Turkish capitals with diacritics (İnce Memed) clear the line above?
   - Are any words broken mid-word?
   - Does the same concept use the same label everywhere?
   - Does a reload or a direct visit keep data-derived titles?
   - Are keyboard focus states visible?
3. Run focused checks for the changed module, then the canonical ones:

   ```bash
   corepack pnpm --filter @legivum/web exec vitest run src/modules/<module>
   ./scripts/legivum lint
   ./scripts/legivum typecheck
   ```

   Report exactly which checks ran; focused runs are not the full suite.

## Reporting a review

Lead with what a user experiences, then the cause in code with file and line
links, then the proposed change. Separate verified bugs (measured or seen in
screenshots) from design opinions, and say which screens you saw in the real
app and which you only read in code.
