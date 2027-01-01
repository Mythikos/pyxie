# Pyxie visual design

This folder is the design for Pyxie's three screens (Board, Repository, Settings) and its mark. Implement it in `Pyxie.Web` with the controls in `Components/Controls`, following [AGENTS.md](../../AGENTS.md) and the [coding standards](../coding-standards.md). Those documents win over anything here.

- `screens/board.html`, `screens/repository.html`, `screens/settings.html`, `screens/mark.html`: static reference pages. Open them in a browser to see the target. They are a visual spec, not code to paste: every value they use is listed below, and the markup is not the controls' own.
- `assets/pyxie-mark.svg` (eyes open), `assets/pyxie-mark-asleep.svg` (eyes closed), `assets/pyxie-mark-small.svg` (16 px and favicon; no inner ears, wider blaze and solid eyes so it reads at that size).

The app is named for Pyxie, a gray-and-white cat. The palette and mark come from her: gray coat, a white blaze up her face, green eyes, pink nose. Keep the mark exactly as drawn; do not redraw it, add expressions, or use it as decoration beyond the places listed under **The mark**.

## Tokens

Put these in one place as CSS custom properties (for example a `:root` block in the app's stylesheet). The controls read them too (`wwwroot/controls.css`).

### Colors

| Token | Value | Use |
| --- | --- | --- |
| `--pyx-coat` | `#232429` | Header bar, dark badges, code editor background |
| `--pyx-coat-mid` | `#3A3B42` | Merge badge, running merge outline |
| `--pyx-coat-light` | `#7B7C85` | Mark fill |
| `--pyx-ground` | `#F6F6F3` | Page background, inset panels |
| `--pyx-surface` | `#FFFFFF` | Cards, panels |
| `--pyx-lane` | `#EDEDE9` | Board lane background, neutral chip background, row dividers |
| `--pyx-border` | `#E3E3DF` | Card and panel borders |
| `--pyx-border-strong` | `#D6D6D1` | Input and secondary-button borders |
| `--pyx-text` | `#1E1F23` | Body text |
| `--pyx-text-2` | `#4A4C53` | Secondary text, table headers |
| `--pyx-text-muted` | `#63656D` | Metadata (4.5:1 or better on white and on `--pyx-lane`) |
| `--pyx-header-text` | `#B9BAC2` | Inactive nav and metadata on the header bar |
| `--pyx-eye` | `#8DBE5A` | Mark eyes, progress fill, running-status border |
| `--pyx-primary` | `#3D7336` | Primary buttons, switches, checkboxes, selected tab underline, links |
| `--pyx-primary-hover` | `#2F5C29` | Primary hover, green text on tints |
| `--pyx-success` | `#4E8A34` | Passed icons, round trail success |
| `--pyx-success-tint` | `#EAF3E2` | Feature chip, Work/Review/Challenge/Proof check stage badges |
| `--pyx-nose` | `#E8939F` | Mark nose only |
| `--pyx-ear` | `#F0AEB8` | Mark inner ears only |
| `--pyx-pink-tint` | `#FBE9EC` | Bug chip, Resolve badge, argument-token highlight |
| `--pyx-pink-text` | `#8E2F42` | Text on the pink tint |
| `--pyx-error` | `#C23B3B` | Round trail setback |
| `--pyx-error-text` | `#A12D2D` | Error reason text, exhausted attempt count |
| `--pyx-error-tint` | `#FFF7F6` | Error card background |
| `--pyx-error-border` | `#E8AFAC` | Error card border |
| `--pyx-amber` | `#D19A2E` | Gates lane dot, running gate outline |
| `--pyx-amber-text` | `#B7791F` | Running gate spinner arc |
| `--pyx-amber-tint`, `--pyx-amber-border` | `#FBF4E6`, `#EBD3A2` | Warning background and border |
| `--pyx-switch-off` | `#CFCFCA` | Switch off, skipped round |

Lane dots: Queue `#8A8C94`, In Progress `#6FA34A`, Gates `#D19A2E`, Review `#D17F8F`, Challenge `#8E2F42`, Complete `#3D7336`.

### Type

- UI: **Inter** 400/500/600/700. Mono (branches, commands, paths, SHAs, attempt counts, durations): **JetBrains Mono** 400/500. Wordmark and page titles only: **Outfit** 600.
- All three are SIL OFL. Pyxie runs locally, so self-host the woff2 files under `wwwroot` instead of loading Google Fonts, with system fallbacks (`system-ui, sans-serif`; `ui-monospace, monospace`).
- Sizes: card title 14/600, body 13–14, metadata 12–12.5, chips 11/600, section heading 17/600, lane heading 13/600, page title (Repository project name) Outfit 26/600, wordmark Outfit 22/600.

### Shape and spacing

- Radius: chips and pills 999 px; buttons and inputs 7–8 px; cards 10 px; lanes and panels 12–14 px.
- Card: 1 px `--pyx-border`, padding 12, inner gap 8–9. Running cards add `box-shadow: 0 1px 2px rgba(20,20,25,0.05)`. No other shadows, except `--pyx-shadow-segment` (`0 1px 2px rgba(20,20,25,0.08)`) under the chosen half of a segmented control, and those of dialogs and dropdown lists.
- Page padding 20–24; gaps between lanes 14, between panels 16–20.
- Heights: header controls 36, lane and card buttons 28–30, table row inputs 18×18.

## The mark

Use the SVGs as they are (embed inline, or reference them from `wwwroot`).

- **Header**: mark at 32 px plus the `pyxie` wordmark, linking to the Board.
- **Pipeline status** (header, left of Start/Stop): a pill holding the mark at 22 px, eyes open while the pipeline runs (`Running`, with `n of Pipeline:Workers`), closed while it is stopped (`Stopped`). Running pill: background `rgba(141,190,90,0.14)`, border `rgba(141,190,90,0.35)`, label `#CFE6B8`. Stopped pill: background `rgba(255,255,255,0.06)`, border `rgba(255,255,255,0.14)`, label `#D9DAE0`.
- **Pyxie's own work**: the Merge round's badge on a card ("Merging") and merge commits Pyxie wrote in Repository history (the merges that land cards, and her merges of the target branch into a card's branch) use the mark as their avatar. Every other commit gets its author's initial in a `--pyx-lane` circle, including an agent's commit signed with Pyxie's name.
- **Favicon**: `pyxie-mark-small.svg`.

Nowhere else. No mascot in empty states or helper text (see UI restraint in AGENTS.md).

## App shell

One header bar in `--pyx-coat`, wrapping on narrow screens: mark and wordmark, nav (Board, Repository, Settings; active item white on `rgba(255,255,255,0.10)`, others `--pyx-header-text`), a flexible spacer, the open project's name with its target branch in a mono chip, then pipeline status and Start (primary green, play icon) or Stop (outlined white, square icon). Replace whatever header and nav the app has now; do not add a sidebar.

## Board

- Card dialogs place **Media** immediately above **History**. Reuse the existing dialog, type, spacing, borders, and colors. A small secondary **Attach files** button appears for editable Queue context; the empty section has no explanatory paragraph. Upload progress and failures appear only when relevant. Context and output by round use a compact responsive grid, with contained image previews and filenames that wrap. Native video/audio controls do not autoplay. Preview offers Back and Download, stays within the dialog, and returns keyboard focus to Media. Older output expands in place. Closed cards use the same read-only dialog through Repository history's Card link.

- Six lanes from `CardLifecycleRules.BoardLanes`, in a grid of `repeat(6, minmax(216px, 1fr))` inside a horizontal scroll box: all six fit a 1440 px wide window, and on narrower screens the lanes scroll sideways rather than stacking.
- Lane header: colored dot, lane name, card count. **Add** (secondary button with plus icon) appears only on the Queue lane.
- Card, top row: stage badge (active lanes only), category chip, attempt count on the right in mono (`2/5`; Queue cards that have not run show only the limit). What does not fit beside a long badge wraps to a second line, so a category like Feature stays whole in the narrowest lane. Then the name. Then a footer.
- Stage badges: Work, Review, Challenge and Proof check, a green tint with a dot; Resolve, a pink tint with a merge icon; Merge, a coat-dark pill with the mark, reading "Merging". Challenge, Proof check and Merge rounds all run in the Challenge lane, so there the badge says which. A gate round shows the enabled gates as a small list on `--pyx-ground` (passed: green check; running: amber arc; waiting: dashed gray circle) with durations.
- Footer of active cards: the round trail (one 10×10 square per round, radius 3, latest 20 at most), the agent running the round, and elapsed time on the right in mono. Trail colors:
  - Completed, Passed, Approved, Merged, Resolved, Held, Dismissed: `--pyx-success`.
  - Failed, Rejected, Conflicted, Errored, Blocked, Challenged, Upheld: `--pyx-error`.
  - Skipped, Declined and Interrupted: `--pyx-switch-off`.
  - Outdated and Unproven: `--pyx-amber`.
  - The open round: a 2 px outline in its stage color (Work/Review/Challenge/Proof check green, Gate amber, Resolve `#D17F8F`, Merge `--pyx-coat-mid`).
  - Give the trail `role="img"` and an `aria-label` that lists the rounds in words.
- Queue cards: the worker and reviewer names ("Claude · Codex", or "No reviewer").
- The card dialog has a **Challenge** select under Reviewer (Never, Challenger's choice, Always), only while the project has a challenger; a new card starts on Challenger's choice. A read-only card shows its setting as text, also after the challenger is gone unless it is Never.
- A card in Error sits at the top of the Queue with `--pyx-error-tint` background, `--pyx-error-border`, the attempt count in `--pyx-error-text`, the stop reason under the name next to an alert icon, and Retry (primary, with a retry icon) and Edit (secondary) buttons.
- A resolve round also shows the conflicting files under the name ("Conflict in `docs/pipeline.md`").
- Complete cards: when they finished on the right, then "Merged" with a check and a Close button.
- Category chips: a category's color is its chip's background, any color at all. The quick colors are the tints with their text tokens: Neutral `--pyx-lane` with `--pyx-text-2`, Green `--pyx-success-tint` with `--pyx-primary-hover`, Pink `--pyx-pink-tint` with `--pyx-pink-text`; Feature, Bug and Chore start green, pink and neutral. Any other color gets text in its own hue, deep on a light color and pale on a dark one, at 7:1, or black or white where neither reaches 7:1; never below 4.5:1. Focus rings inside such a chip are drawn in its text color.

## Repository

- Two columns that wrap: Projects panel (`flex: 1 1 300px; max-width: 360px`) and the repository (`flex: 999 1 640px; min-width: 0`).
- Projects panel: title, then an import box on `--pyx-ground` with a Folder/URL segmented control, a labelled mono input and a dark Import button. Then the project list: the open project highlighted (`#F3F8EE` background, 3 px `--pyx-primary` left border, "Open" chip, Close button); others show Open, and every project that is not open an icon-only Remove (a delete icon with an `aria-label`), also one whose folder is gone. Remove asks in the row, under the source: "Deletes its hub, cards, and settings." in 600 weight, with Cancel, which takes the focus, and Confirm (danger) at the end; Cancel or a refusal gives the focus back to Remove. A background import shows "Importing" and a thin progress bar. Open, Close, Remove, and Confirm are disabled while the pipeline runs; follow the existing service rule and show its message.
- Repository header panel: project name in Outfit, the target branch in a mono chip with a lock icon, then Origin and Hub rows. Both locations are mono code boxes with Copy buttons and independent Copied feedback. Origin copies the displayed value without credentials.
- Tabs: Files, History, Branches (with count), with the selected tab underlined in `--pyx-primary`. To the right: a labelled branch select and a Zip download button.
- History lists the branch's first-parent line, which is what landed on it. Rows: avatar (the mark for Pyxie's merge commits, an initial otherwise), commit subject, a "Card N" chip on the merges that landed a card, author and relative time, and the short SHA in mono on the right.

## Settings

- A section nav (Agents, Gates, Categories, Sandbox, Instructions, Global) linking to anchors, beside one column of panels that stops at 1100 px wide. Under the nav, past a divider: Export and Import, secondary buttons with download and upload icons; on narrow screens they follow the nav, at the end of its row where they fit and at the start of the next row where they do not.
- **Import** opens the file picker; a picked file opens a dialog titled "Import settings" with a checkbox per section the file holds, all ticked, labelled with the section titles. Under a section: "Removes …" in 600 weight when it would remove items and, in the same weight, how many cards would no longer be challenged when it takes the challenger away, or its problems in `--pyx-error-text`. Import (primary) waits while nothing is ticked or a ticked section has problems; a refusal shows in a danger alert, one reason per line. A file that cannot be read shows why, with Close only. No success message: the dialog closes and the panels show the result.
- **Agents**: a table in a horizontal scroll box with the columns Name, Harness, Authentication, Command (mono, with `{TOKEN}`s highlighted on the pink tint), Work, Review, Challenge, Resolve, and an icon-only Edit button with an `aria-label`. Work and Review are checkboxes; Challenge and Resolve are each a radio group with a None row at the end, because only one agent can be the challenger and only one the merge agent. A refused change, such as None while a card must always be challenged, shows its message above the table and the controls go back to what is stored. None for the challenger asks under its row when it would end the challenge of cards ("3 cards that are not complete will no longer be challenged." in 600 weight), with Cancel and Confirm (danger); the focus stays on the radio, so the arrow keys can move on, and choosing an agent answers it too. None is about the challenger the table shows: the question goes when the table shows another or none, and when another agent took the role meanwhile a message above the table names it ("Agent 'Bob' is the challenger now, so nothing was changed."). The agent editor asks the same in its footer, after Cancel and Confirm, when a save would drop the role; deleting the challenger adds the sentence to its one confirmation. "Add agent" sits in the panel header.
- **Gates**: an ordered list with a drag handle, name, mono command, timeout, and an on/off switch (`role="switch"`). Disabled gates render in `--pyx-text-muted`. "Add gate" sits in the panel header.
- **Categories**: chips with a remove button each; a chip's name turns it into an inline editor in the chosen color. The editor and the add form after the chips (input, color, Add) share one color choice on a white pill: the three quick colors as swatches, then a fourth swatch that opens the browser's color picker and shows the chosen color while it is not a quick color.
- **Sandbox**: the Dockerfile in a dark mono editor (`--pyx-coat` background, `#E6E6E3` text). Under it: check and "Built" plus the image tag in mono while the image for the saved Dockerfile is on the machine, and the error and the end of the log when its last build failed, then Build (secondary) and Save (primary). While the image builds, whoever started the build, Build reads Building with a spinner and is disabled. A build started from this page adds Cancel. Beside it: Sign-ins, listing the Claude Code token and the Codex sign-in as Found (green check) or Not found.
- **Instructions**: a segmented control (Worker, Reviewer, Challenger) over the Markdown editor of the chosen role, with its template fields and a preview of a sample round (for the Challenger, a second select beside it previews a card on Challenger's choice or on Always), then Restore default (secondary) for that role and Save instructions (primary) for all three.

## Open questions: raise these rather than invent an answer

1. **Live gate progress and elapsed time** on running cards need data the board summary may not expose yet. "Showing a running round's live output" is an open decision in `docs/pipeline.md`. If the data is not there, ship the cards without it and say so; do not add polling or new runtime plumbing without asking.
2. **Inline role editing on the Agents table** writes immediately. Today's editor may be a dialog. Removing CanWork or CanReview can be refused (`AgentService`), so if the table edits inline it must show the `ServiceResult` message and revert. Otherwise keep the dialog and make the table read-only.
3. **The "Card N" chip on merge commits** needs the card id in Pyxie's merge commit, or a lookup. Use what exists; don't parse free text.
4. **Import progress** may not have a percentage. Use an indeterminate bar if it doesn't.

## Done means

- `dotnet build -warnaserror`, `dotnet test` and `dotnet format --verify-no-changes` pass. Report exactly what passed, failed, or could not run.
- No parameter is named that its component does not declare (`RazorComponentParameterTests`).
- The running app was checked against the reference pages at desktop width and at about 400 px wide, and the report says what was and was not verified visually.
- Text contrast is at least 4.5:1. Icon-only buttons have `aria-label`s. Controls are real buttons, inputs and links.
