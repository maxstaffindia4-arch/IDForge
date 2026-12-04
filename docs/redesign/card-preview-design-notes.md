# Card preview window — UX Pilot design reference

Reference mockup: `card-preview-design.html` (open in browser — shows card + fallback states).
Sample image: `card-preview-sample.png` = REAL IDForge card render (`assets/preview_full.png`).
Source: UX Pilot export, 2026-12-04 — mock card replaced with the app's own card image.

## Design summary
- Window 480×720 (min 360×480), custom title bar: `fa-id-card` icon +
  "Card preview — {employee name}" (truncates) + close (hover → red).
- Stage: `#f3f4f6` with subtle dot-grid backdrop (`radial-gradient` 16px grid);
  the card PNG centered, `object-contain` (letterboxed, never cropped),
  rounded 10px, thin dark border + large soft shadow — looks like a physical card.
- Footer bar (36px, top border): "{name} | Esc to close" centered, 11px muted.
- Fallback state: same chrome; stage shows image-icon circle +
  "Preview unavailable" + "The card image could not be found."
- IMPORTANT: the image is the app's own rendered card PNG — the design only
  covers window chrome/stage/footer; no card artwork changes.

## WPF mapping notes
- Title: keep "Card preview — {name}" (already matches).
- Stage → Grid with dotted background (TileBrush of 1px dot, 16px tile) +
  Image Stretch=Uniform, Margin ~24, Effect=DropShadowEffect.
- Footer → Border top, centered TextBlock "{name}  |  Esc to close".
- Fallback → show when file missing/corrupt (currently caller checks File.Exists;
  also handle BitmapImage decode failure inside the window).
- Custom title bar: same WindowStyle=None decision as Help/Manage batches —
  all three should share one chrome approach.
- Keep resizable (CanResizeWithGrip) — image refits automatically via Viewbox/Uniform.
