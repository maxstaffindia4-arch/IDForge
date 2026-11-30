# Review window — traceability (REVIEW_VISUAL_PARITY_PLAN rev 3 + overrides)

Spec: `REVIEW_VISUAL_PARITY_PLAN.md` (rev 3) plus the 15 post-plan overrides.
Implementation: `src/IDForge/ReviewWindow.xaml`, `src/IDForge/ReviewWindow.xaml.cs`,
`src/IDForge/BatchRow.cs` (review-state props), `src/IDForge/MainWindow.xaml.cs`
(`IssueApprovedRowsAsync(Window?)`, `BatchDisplayNameForReview`, `RefreshBatchThumbsPublic`).

Screenshots are captured from the running exe by `tools/backup-shots.ps1`-style UIA
drivers. **Status: workstation locked — all `review-*.png` shots are PENDING** until
the PC is unlocked; `CopyFromScreen` captures the lock screen otherwise.

| Plan item | Requirement | Implementation | Test | Screenshot |
|---|---|---|---|---|
| §2 / R1 | Popup from Batch (Ctrl+R), native min/max/close, title "IDForge — Review: \<batch\>" | `ReviewWindow.xaml` Window (default chrome); opened via `MainWindow.OpenReview` (Ctrl+R); `Title`/`TxtBatchName` set in ctor | `Phase5Tests.Review_Opens_With_List_Preview_And_Navigation` (title prefix), `StartupTests` | review-header-1280x800.png (pending) |
| §2 / override 5 | Popup window, not a page | `ShowDialog()` + `Owner = MainWindow` in `OpenReview` | same | review-header-1280x800.png |
| §2 header | "Batch" label + name, divider, progress block, lock hint, Issue batch button | `TxtBatchName`, divider Border, `TxtProgressHead`/`TxtProgressRest`/segmented bar, `TxtLock`, `BtnIssueBatch`/`TxtIssueBatchLabel` | `ReviewParityTests.Progress_Counts_And_Bar_Segments_Match_Rows`, `Issue_Batch_Unlocks_When_All_Approved_Or_Skipped` | review-header-1280x800.png, review-locked/unlocked (pending) |
| §3 / R12 | Search "Find name or ID" (Ctrl+F) + "Show:" dropdown, 6 options | `TxtSearch` + `CmbFilter` (All / Not yet approved / Needs attention / Ready to review / Approved / Issued); `FilterRow`, `RefreshView`, `UpdateShowing` | `ReviewParityTests.Search_And_Show_Filter_Narrow_List`, `Phase5Tests.Review_Filter_Narrows_Row_List` | review-list-1100x700.png (pending) |
| §3 rows | 36×44 thumb, name, "#n", mono Employee ID, status pill, error line | `ReviewRowTemplate` DataTemplate; `BatchRow.Thumb`, `RowNumberLabel`, `EmployeeIdLabel`, `ReviewPill*`, `ReviewErrorText` | `ReviewParityTests.Review_Pill_Labels_Match_Plan`, `Approved_And_Reissue_Pill_States` | review-list-1100x700.png |
| §3 selected row | AccentBrush + blue border | `ReviewRowContainer` style `IsSelected` trigger | visual — screenshot | review-list-1100x700.png |
| §3 footer | "↑ ↓ to move in the list · Enter to open" | static TextBlock under `LstRows` | visual | review-list-1100x700.png |
| §4 banner | Banner text per state (Draft/Attention/Ready/Approved/Re-issue/Issued/Processing) | `UpdateBanner` + `RunBannerLead`/`RunBannerText`; `IssueInfo` for issued/re-issue dates+versions | `ReviewParityTests` pill/banner states; manual via `UpdateStatusBlock` | review-preview-approved-1280x800.png (pending) |
| §4 card | Own template render, fitted, − Fit + zoom | `ImgPreview` + `CardBox` + `BtnZoomOut`/`BtnZoomFit`/`BtnZoomIn`; `ApplyCardSize`, `_zoomFactor`; `UpdatePreviewAsync` (locked clone) | `Phase5Tests.Zoom_Adjustment_Survives_Row_Switch`, `Review_Rapid_Nudge_While_Preview_Renders_Does_Not_Crash` | review-preview-approved-1280x800.png |
| §4 caption | "Card n of m" + "Arrow keys move the photo" on focus | `TxtCaption`, `UpdateCaption`, `PreviewScroll_GotFocus/LostFocus` | visual | review-preview-approved-1280x800.png |
| §5 / R9 / R16 | Details panel always visible, field order: name, position, ID+blood, contract+print date, validity, photo panel, bg radios, print edges, status block | `ColDetails` never collapsed; `PnlDetails` field order; `PosPanel` shared `PhotoPositionPanel`; `ChkPrintEdges`+`RctPrintEdges`; status block `TxtStatusHead`/`TxtStatusDetail`/`TxtStatus`/`BtnUnapprove`/`BtnApproveInline` | `Phase5Tests.RemoveBg_Toggle_*`, `Both_Screens_Use_Same_Photo_Position_Panel`, `ReviewParityTests.Unapprove_Allowed_For_Approved_Not_Issued` | review-details-1280x800.png (pending) |
| §5 / R10 | Print edges preview-only checkbox | `ChkPrintEdges` + `RctPrintEdges` overlay; `UpdatePrintEdgesVisibility`; never sent to `RenderCard` | visual | review-details-1280x800.png |
| §5 / R11 | Three background radios (shared panel) | `PhotoPositionPanel.RadBgWhite/Model/Keep` → `PosPanel_BgMode` → `row.BgMode` | `Phase5Tests.RemoveBg_Toggle_Switches_Mode_And_Enables_Selector`, `RemoveBg_Toggle_Works_On_Both_Screens` | review-details-1280x800.png |
| §5 status block | Ready→"Not approved yet"+hint+Approve btn; Approved→"Approved"+Unapprove; attention→error; issued→date+version | `UpdateStatusBlock` per `ReviewState`; `BtnUnapprove`/`BtnApproveInline` | `ReviewParityTests.Unapprove_Allowed_For_Approved_Not_Issued` | review-unapprove-1280x800.png (pending) |
| §5 / override | History tab | `BtnTabHistory`/`PnlHistory`/`TxtHistory`, `UpdateHistory` (IssuesForEmployee) | manual | review-details-1280x800.png |
| §6 / R8 | No Save draft / Ctrl+S; auto-save | `SaveDraft_Click` removed; `_persistDebounce`→`PersistBatchRow` | `Phase5Tests.Bottom_Bar_Has_Spec_Buttons` (asserts no BtnSaveDraft) | review-footer-860x620.png (pending) |
| §6 footer | Previous, Skip, Issue this card only, Approve & next (primary), Next | `BtnPrev`/`BtnSkip`/`BtnIssueThis`/`BtnApproveNext`/`BtnNext` + `TxtIssueThisLabel` | `Phase5Tests.Bottom_Bar_Has_Spec_Buttons`, `Approve_Issue_Button_Runs_Approve_Then_Same_Issue_Path` | review-footer-860x620.png |
| §6 / override 7 | Issue this card only = Ctrl+I, stays on card; "Re-issue card" label | `IssueThis_Click`→`IssueRowAsync(confirm:true)`; no `Move` after success; `TxtIssueThisLabel` re-issue detection | `Phase5Tests.Issued_Row_Cannot_Be_Issued_Again`, `Invalid_Row_Issue_Writes_Nothing` | review-footer-860x620.png |
| §6 / override 6 | Approve & next = Ctrl+Enter, whole-card approve, next not-approved | `ApproveNext_Click`→`MoveToNextActionable`; `OnPreviewKeyDown` Ctrl+Enter | `ReviewParityTests.Approve_Next_Selects_Next_Not_Approved_Row` | review-footer-860x620.png |
| §6 / R14 | Skip for now / Include again | `Skip_Click` toggle + `MoveToNextActionable`; `BtnSkip.Content` dynamic | `ReviewParityTests.Skip_Toggles_And_Moves_To_Next_Actionable` | review-footer-860x620.png |
| §6 | Action buttons disabled w/ tooltip on error/processing | `UpdateActionButtons` sets `IsEnabled`+`ToolTip` | visual | review-footer-860x620.png |
| §7 / R6/R7 | Issue batch gated on all approved-or-skipped; "Approve or skip N more to unlock" | `UpdateIssueBatchButton`, `UpdateProgress`; `IssueBatch_Click`→`owner.IssueApprovedRowsAsync(this)` | `ReviewParityTests.Issue_Batch_Unlocks_When_All_Approved_Or_Skipped`, `Progress_Counts_*` | review-locked/unlocked-1280x800.png (pending) |
| §7 bar | Segmented bar, zero segments hidden | `SegApproved`…`SegDraft` GridLengths; `UpdateProgress` | `ReviewParityTests.Progress_Counts_*` | review-header-1280x800.png |
| §8 / R17 | Status pills per state table | `BatchRow.ReviewState`/`ReviewPill*` (frozen brushes) | `ReviewParityTests.Review_Pill_Labels_Match_Plan`, `Approved_And_Reissue_Pill_States` | review-list-1100x700.png |
| §9 | No horizontal scroll; fits 860×620/1100×700/1280×800 | `ColList`/`ColDetails` `ApplyLayout` breakpoints; `ScrollViewer.HorizontalScrollBarVisibility=Disabled` on list | `ReviewParityTests.Review_Opens_At_All_Spec_Sizes` | all review-*.png |
| §10/R19 | Breakpoints 272/340 (232/300 under 1280), min 860×620 | `ApplyLayout` | `Review_Opens_At_All_Spec_Sizes` | review-header-860x620.png, review-footer-860x620.png |
| §11.8 / R18 | Keyboard: Ctrl+Enter, Ctrl+I, Ctrl+Shift+I, Alt+←/→, Ctrl+F, Esc→list, F1 help, preview arrows | `OnPreviewKeyDown`, `PreviewScroll_PreviewKeyDown`, F1→`HelpWindow` | manual + `Phase5Tests` seams | review-footer-860x620.png |
| override 12 | Unapprove until batch issued; issued → re-issue only | `Unapprove_Click` guard (`Status=="Issued"` blocked); `UpdateStatusBlock` hides link | `ReviewParityTests.Unapprove_Allowed_For_Approved_Not_Issued` | review-unapprove-1280x800.png |
| override 13 | Position/Contract dropdowns; Blood beside Employee ID; Contract beside Print date | `CmbPosition`, `CmbContract` (Config sources); paired Grids in `PnlDetails` | `Phase5Tests` field tests via shared names | review-details-1280x800.png |
| override 14 | Version number only, never git hash | No hash shown anywhere in Review window | visual | review-details-1280x800.png |
| override 15 | Auto-save on; no Re-issue/Reprint in window | `_persistDebounce`; no such buttons exist | `Bottom_Bar_Has_Spec_Buttons` | review-footer-860x620.png |
| overrides 1–4 | No menu bar, no Save draft, About/Help in rail, Clear-all in Settings only | unchanged app-wide; Review has neither | `NewCardParityTests.Owner_Decisions_*` | n/a |

## Not done / pending

- **All `review-*.png` screenshots** — blocked: workstation locked, screen capture
  returns the lock screen. Resume with `tools/backup-shots.ps1`-style driver once unlocked.
- `review.ps1` live check — same blocker.
- Part-per-commit split (A–F): implemented as one coherent rewrite of
  `ReviewWindow.xaml`/`.xaml.cs` — the parts share both files, so a single
  implementation commit covers A–F; tests in `ReviewParityTests.cs` + updated
  `Phase5Tests.cs`.
