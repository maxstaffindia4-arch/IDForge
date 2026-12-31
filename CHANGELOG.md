# Changelog

## v1.5.0 — 2026-12-31

### Added
- **Templates settings section** — Settings → Templates is a new home for
  card-design and card-option management:
  - *Card templates* — lists templates (built-in **Default** for now, with
    the card designer coming later); supports rename, set-as-default, and
    delete for user-added templates.
  - *Position options* — add, rename, remove, and reorder the position
    values offered on new cards.
  - *Validity options* — rename the two contract types and set each one's
    duration in months (e.g. `12` = one year); durations show an
    approximate years caption.

### Changed
- **Card options are now user-editable** — positions, the two validity
  rules, and templates moved from compile-time constants into a persisted
  store (`card-options.json`). Every dropdown, validator, batch import, and
  the card renderer reads the live lists, so changes apply immediately.
- **Contract type in the new-card form** is now driven by the validity
  rules instead of fixed labels.

### Fixed
- **Retired option values keep working** — renaming or removing a position
  or contract label no longer strands old records: existing cards keep
  their original text, re-issue still computes validity from the old
  duration, and the card form locks the affected dropdown (position combo
  or contract radios) with an explanatory hint instead of silently
  rewriting the card. Re-adding the same label restores it as a current
  option.

## v1.4.0 — 2026-12-15

### Added
- **Backup manager window** — Tools → Restore / Settings → Restore… now opens
  a list of all `*.idbackup` files (newest first) with per-row Restore, Rename,
  and Delete, plus "Restore from file…" and "Back up now". File details
  (cards/photos/images/size) load in the background; the table fits at any
  window width with a computed minimum size and no horizontal scrolling.
- **Custom window chrome everywhere** — main window and every dialog share a
  rounded title bar with icon, title, and close button; resizable dialogs get
  resize grips.
- **Manage batches: multi-select delete** — select multiple rows and delete
  them in one transaction.

### Changed
- **Data directory split** — installed builds keep data in
  `%LOCALAPPDATA%\IDForge`; dev/publish builds use a separate directory so
  test runs never touch live data.
- **Settings cleanup** — removed always-locked rows, tidied New-card defaults
  card and Clear-all spacing.
- **UID row height fix** — UID warning text no longer clips in batch rows.
- **Installer pipeline** — `tools/release.ps1` publishes a verified
  self-contained win-x64 build, refuses to package user-data files, compiles
  the Inno Setup installer, and optionally publishes the GitHub release.
  Installer is ~241 MB (en-only satellites, ultra64 compression).

## v1.3.0 — 2026-12-04

### Added
- **Issue batch dialog** — issuing a batch now shows a summary first: card
  counts, an amber panel listing rows that will be re-issued, and a mandatory
  confirmation tick before cards are produced.
- **Redesigned Help window (F1)** — topic pills (Keyboard shortcuts, Quick
  start, Troubleshooting), key-cap chips for shortcuts, and a custom title bar.
- **Redesigned Manage batches window** — row list with Open/Completed status
  pills, current-batch indicator, and Delete / Rename / Open / Close footer.
- **Redesigned card preview** — dot-grid stage with the rendered card,
  letterboxed with a soft shadow, and a "name | Esc to close" footer.
- **Redesigned Re-issue card dialog** — proper date picker whose calendar
  disables dates before the last print date, with inline error messages.

### Changed
- **Dialog standardization** — all dialogs share the AppDialog anatomy
  (heading → muted sentence → details → buttons) with consistent 440–560px
  sizing; restore-refusal, delete-old-backups, and card-folder-blocked prompts
  now list the affected files and offer the right next action.
- **New card popup modes** — the popup now has explicit mode buttons
  (Update record / Re-issue card / Cancel for re-issue; Save changes /
  Re-issue / Cancel for edit) and warns before discarding unsaved changes.
- **Record dialogs** — Edit record locks the Employee ID with an accent
  banner; Delete record defaults to the safe "Keep record" choice.
- **Screen states & messages** — empty/error states and status messages
  updated to match the new dialog copy.

### Fixed
- **Resume prompt loop** — clicking Cancel on "Resume unfinished batch?" now
  completes *all* open batch sessions, so older unfinished batches are never
  re-offered on the next launch (they remain in Manage batches).

## v1.2.3 — 2026-11-23

### Fixed
- **Batch Review list showed class names** — rows now display
  "Name — UID<digits>" (e.g. `Mehdi Hasan Sakib — UID20250318`) with
  `(no name)`/`(no UID)` fallbacks, ellipsis truncation + tooltip, and live
  updates when name/UID is edited in the review panel.

## v1.2.2 — 2026-11-23

### Fixed
- **Stale photo cutouts** — cache filenames are now pipeline-versioned
  (`v{N}_….png`); files from older versions are deleted on startup and their
  DB references cleared so photos regenerate.
- **Batch grid edits lost** — dropdown/text edits in the batch grid now save
  to the database immediately and re-validate the row's Status column.
- **Preview at small screens** — form column narrowed and a letterbox-fit
  calculation guarantees the whole card stays visible at 1366×768 and up.

### Changed
- **Auto-fit ratios configurable** — `faceHeightRatio`, `headTopRatio`,
  `hairAboveFaceRatio` moved to `%LOCALAPPDATA%\IDForge\config.json`
  (created on first run, `//` comments allowed). `faceHeightRatio` default
  lowered 0.58 → **0.48 (PROVISIONAL — pending owner calibration)**.

## v1.2.1 — 2026-11-21

### Fixed
- **Window opened off-screen** — the main window now sizes itself to the
  primary work area (taskbar excluded, max 95%), restores the previous
  position only when it is still on a connected screen, and falls back to
  centered otherwise. Bounds are saved on close.

### Added
- **About dialog** — `?` button at the top-right of the main window shows the
  app name, version, and creator credit.

## v1.2.0 — 2026-11-21

### Fixed
- **Re-issue did nothing** — the dialog's Re-issue button had no click handler,
  so `ShowDialog()` never returned true and the handler exited silently. The
  date is now a plain text field parsed strictly as `dd/MM/yyyy` (en-GB; `1/7/2027`
  = 1 July 2027) with inline validation and a format hint; empty/unparseable
  dates and dates before the last print date are rejected with a message.
  Re-issue now always asks for confirmation (name, UID, print date, valid-until)
  and runs through the same `CardIssuer` transaction as Approve & Issue —
  render, verify files, one DB transaction, audit entry; failures save nothing
  and are logged.
- **Photo edge artifacts in Model mode** — the u2net cutout was written into a
  premultiplied-alpha bitmap with straight-alpha colors, producing dark/cyan
  fringes on hair and head edges, plus border-leak arcs in the photo window
  corners. The matte is now straight alpha, and a new post-process keeps only
  the face's connected component, erodes + feathers the edge, clamps the outer
  4 px border, and decontaminates edge colors from the original background.
  Plain-white mode gets the same cleanup.

### Changed
- **Batch Review** — window title and status line now show the current person's
  name + UID. Approve marks a row ready without issuing; "Issue card" remains
  the optional single-card path; "Batch Issue (N)" appears only after all rows
  are approved/skipped and issues them sequentially.

## v1.1.0 — 2026-11-20

### Fixed
- **App wouldn't launch after install** — all writable data (database, photo
  cache, exports, backups, settings, logs) moved from the Program Files install
  dir to `%LOCALAPPDATA%\IDForge` (`AppPaths`). One-time migration copies an
  existing `idcard.db` next to the exe if present.
- **Card files saved to a hidden folder** — issue, reprint, re-issue, and
  export now show a Save dialog (default: `Documents\IDForge Cards`); batch
  review asks for an output folder once per session.
- **Crash clicking Review / batch rows** — `DgBatch_CellEditEnding` called
  `Items.Refresh()` inside the grid's edit transaction
  ("Refresh is not allowed during an AddNew or EditItem transaction").
  Refresh is now deferred past the commit; review/row-load paths log full
  exceptions to `crash.log` and show friendly messages instead of crashing.
- **Office contact number** — card background regenerated from the corrected
  PSD: `Contact: 01712-109-683, 01703-790-950` (replaces broken glyph-swap
  patch that dropped digits).
- **UID handling** — operator enters digits only (4–15); `UID`/`ID.` prefixes
  and spaces are stripped on input across single card, batch grid, CSV import,
  and paste. Cards store digits, show `ID. <digits>`, barcode encodes
  `UID<digits>`, files stay `UID<digits>_v<N>.png`. One-time DB migration
  converts stored prefixed UIDs (backs up first, stops on conflicts,
  idempotent).
- **Records integrity** — verified photo processing writes only `BatchRows`;
  Employees/CardIssues are created solely by issue actions. Batch count line
  (`Ready to review / Issued / Failed`) now refreshes on every row change.
- **Output format** — PNG at 300 DPI is the default; "Also create PDF"
  checkbox (off by default, persisted) on New Card and Review panels.
  Success messages list only the files actually written.

### Added
- App icon (exe, windows, installer wizard) and Inno Setup installer script.
- ONNX models auto-download on first build when missing (`EnsureOnnxModels`
  MSBuild target + `tools\fetch-models.ps1`); models are no longer in git.
- Version info stamped into the assembly and shown in the window title.

### Tests
- 75 tests, all passing — including UID normalization/migration, PNG-vs-PDF
  output, batch-records isolation, and a golden-image check of the corrected
  contact line.
