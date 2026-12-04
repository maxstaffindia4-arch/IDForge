# Manage batches window — UX Pilot design reference

Reference mockup: `manage-batches-design.html` (open in browser — shows BOTH states side by side).
Source: UX Pilot export, decoded from iframe `srcdoc` on 2026-12-04.

## Design summary
- Window 660×560 (min 520 wide), same custom title bar as Help: `layer-group` icon +
  "Manage batches" + close (hover → red).
- Header row: "Saved batches" (15px semibold) + count pill (e.g. "4") + right-aligned
  hint "Double-click a batch to open it" (only when populated).
- Table in a bordered rounded container, sticky header (`#f9fafb` bg):
  - **Batch** — name (medium); current batch gets small accent "Current" pill
    (replaces today's " (current)" text suffix).
  - **Rows** — right-aligned tabular number.
  - **Created** — `dd/MM/yyyy HH:mm`, muted, tabular.
  - **Status** — pill: Open = blue tint (`primary/10` bg, `#2563eb` text, dot icon);
    Completed = grey pill with check icon.
- Row states: hover `#f9fafb`; selected row = `#e0f2fe` bg + accent text.
- Footer bar (`#f9fafb`, top border): **Delete** far left (red outline + trash icon,
  disabled when no selection), spacer, then **Rename…** (secondary), **Open**
  (primary blue, semibold), **Close** (secondary with blue focus ring).
- Empty state (state 2): same table header, centered folder icon circle +
  "No saved batches yet" + subtext "Batches you save from the Batch page will
  appear here." All action buttons disabled except Close; count pill shows 0.

## WPF mapping notes
- DataGrid → restyle to match: header `#f9fafb`, `divide-y` rows, hover/selected
  accent. Or replace with ItemsControl+Grid if DataGrid styling fights us.
- "Current" pill → small Border+TextBlock accent; keep `IsCurrent` flag on Row.
- Status pill → Border with per-status colors (Open=blue tint, Completed=grey).
- Button order differs from current (Delete left, Rename/Open/Close right) —
  reorder footer; wire same handlers (BtnOpen/BtnRename/BtnDelete/BtnClose).
- Empty state → overlay/placeholder when `sessions.Count == 0`.
- Buttons disable when `Selected == null` (currently they just no-op — add IsEnabled binding).
- Rename/delete still use AppDialog.PromptText / AppDialog.Confirm (already redesigned).
- Custom title bar: same decision as Help (WindowStyle=None vs native chrome).
