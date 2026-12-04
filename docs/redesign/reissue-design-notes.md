# Re-issue card dialog — UX Pilot design reference

Reference mockup: `reissue-design.html` (3 states side by side: default / calendar open / invalid date).
Source: UX Pilot export, decoded 2026-12-04.

## Design summary
- 440px dialog, custom title bar: `fa-id-card` icon + "Re-issue card" + close.
- Body: 15px semibold heading "Re-issue {name}'s card" + muted sentence
  "A new card replaces the one issued on {dd/MM/yyyy}. The old card should be collected."
- "New print date" label + input row: text field (dd/MM/yyyy, tabular nums)
  + calendar button (right segment, border-l). Focus/open state = 2px ring border
  + accent calendar button.
- Calendar popover: month grid (Mon-first), prev/next chevrons, selected day =
  primary blue, out-of-month muted, **dates before last print date disabled
  (greyed + strikethrough)** — matches ValidateReissue guard.
- Error state: 2px destructive border on input + red `fa-circle-exclamation`
  message below ("New print date cannot be before the last print date (…).").
- Footer bar (`#f9fafb`, top border): Cancel · Adjust photo… · Re-issue (primary).

## WPF mapping notes
- ReissueDialog.xaml → rebuild to match: header bar, heading+sentence, labeled
  date field, footer bar. Replace TxtDate TextBox with DatePicker styled as the
  input+calendar-button combo (or TextBox + Calendar dropdown button).
- Validation stays in TryConfirm/_guard — map error text into the new error row
  (icon + red text); also invalid-format message variant.
- Disabled dates in calendar = lastPrintDate (guard already computes it).
- Buttons keep handlers: Cancel (IsCancel), Adjust photo… (Adjust_Click),
  Re-issue (primary, IsDefault).
- Title bar decision shared with Help/Manage batches/Card preview.
