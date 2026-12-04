# Help window — UX Pilot design reference

Reference mockup: `help-design.html` (open in browser — Tailwind + FontAwesome CDN).
Source: UX Pilot export, decoded from iframe `srcdoc` on 2026-12-04.

## Design summary
- Window 680×520 (min 480 wide), custom title bar: `?` icon + "Help" + close (hover → red).
- Body split: left topic nav (~190px, `#f9fafb` sidebar, right border) + right content
  area (`#f3f4f6` bg) containing a white rounded card (`shadow-sm`, scrollable).
- Topics are pill buttons: active = `#e0f2fe` bg / `#1e3a8a` text / medium; inactive =
  `#4b5563` text, hover `#f3f4f6`. Icons: keyboard (regular), book-open, wrench.
- Content card: 15px semibold heading, then rows.
  - Shortcuts: `divide-y` rows, 132px key column with `<kbd>` chips
    (mono 11px, 1px border + 2px bottom border, 4px radius, `#f9fafb` bg) + `+` sep.
  - Guide/Troubleshooting: icon + bold lead-in + body, divided rows.
- Resize grip bottom-right (nwse cursor).
- Narrow (<640px): topics become a horizontal scrollable row on top.

## WPF mapping notes (for implementation)
- Title bar → keep native Window chrome OR custom? Design shows custom bar — WPF
  WindowStyle=None needed if we match exactly; else approximate with native title.
- kbd chips → small Border + TextBlock (mono font = Consolas/JetBrains fallback),
  or a `KeyCap` style in Themes.
- Topic pills → reuse `TocItemButton` style pattern (already exists).
- Content card → Border white, CornerRadius 8, inside ScrollViewer.
- Tab switching → keep `LstTopics` selection logic; swap to Buttons.
- Content text is fixed (see spec) — shortcuts as key-cap rows, guide/trouble
  as icon+text rows.
