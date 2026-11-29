# MacText 1.0.2 — manual test checklist

Status legend: **VERIFIED** = executed and checked on this Mac (evidence noted) · **NOT VERIFIED** = could not be executed automatically; needs a person at the Mac.

Test Mac: MacBook (Apple silicon), macOS 27.0.1, one built-in Retina display (1512 × 982 pt @2x).

## Automated (swift test)

| Area | Status | Evidence |
|---|---|---|
| Formatter: rows, reading order, layout, paragraph/dehyphenation, tables (TSV/Markdown), Markdown lists/headings, escaping | VERIFIED | `TextFormatterTests`, 19 tests |
| OCR on generated images: umlauts/ß, English, mixed de/en/fr/it, two columns, lists, table, small (12 px), large (220 px), light-on-dark, blank, 2×1 px, 6016×3384 px, QR code, cancellation, pixel boxes, warm-up | VERIFIED | `OCRTests`, 19 tests |
| Clipboard: plain-text-only write, snapshot/restore of several items and types, empty clipboard, 64 MB limit | VERIFIED | `ClipboardTests` (private pasteboard) |
| Hotkey: combos, display order, Carbon flags, validation, register/refresh/unregister | VERIFIED | `KeyComboTests` |
| Geometry: display-local rect on main, left/above and lower screens, clamping, pixel size | VERIFIED | `GeometryTests` |
| Data detection, history limit 20, settings persistence | VERIFIED | `DataDetectionTests`, `HistoryTests` |

## Live screen (MACTEXT_UI_TESTS=1)

| Area | Status | Evidence |
|---|---|---|
| ⇧⌘T opens Apple's own screenshot selection (`screencapture -i`) | VERIFIED | visible 73–85 ms after the hotkey, through `ScanCoordinator` |
| Pressing ⇧⌘T again cancels; no file or folder left; clipboard untouched | VERIFIED | `testHotkeyOpensAppleSelectionAndSecondPressCancels` |
| Capture of another app's window → text on the clipboard (plain text only) | VERIFIED | "Probe Größe 4711" copied; single plain-text item |
| Restore Previous Clipboard brings back all items and types | VERIFIED | 2 items with string, RTF and URL restored exactly |
| Two scans in a row still restore the original clipboard | VERIFIED | `testTwoScansKeepTheOriginalClipboardForRestore` |
| No text → clipboard not written (changeCount unchanged) | VERIFIED | `testNoTextLeavesClipboardUntouched` |
| Every result-panel mode contains the recognised text | VERIFIED | checked for all available modes |
| Speed: recognise + copy after the hand-over | VERIFIED | 60–64 ms (one line), 160–246 ms (900×400 pt), 235–241 ms (full screen) |
| Capture file deleted right away; private folder 0700 | VERIFIED | `CaptureHandoverTests`, no `MacText-capture-*` left |

## Manual (needs a person)

| # | Step | Expected | Status |
|---|---|---|---|
| 1 | First launch from /Applications | Permission popup (no permission) | NOT VERIFIED |
| 2 | Open System Settings → allow → Restart MacText | MacText relaunches, "MacText is ready" notice | NOT VERIFIED |
| 3 | Press ⇧⌘T with real keyboard | Apple's screenshot crosshair with coordinates | NOT VERIFIED (started programmatically: VERIFIED) |
| 4 | Drag over text with real mouse | "Text copied" right after letting go (no 5 s floating-thumbnail delay); ⌘V pastes plain text | NOT VERIFIED (synthetic mouse input needs Accessibility) |
| 5 | Drag over empty area | "No text found"; clipboard unchanged | NOT VERIFIED |
| 6 | Click Show | Result panel; modes, Tab/arrows, ⌘C, Esc | NOT VERIFIED |
| 7 | Restore Previous Clipboard | Previous content back (e.g. an image) | NOT VERIFIED (logic VERIFIED in tests) |
| 8 | Translate | System translation sheet, replaces text | NOT VERIFIED |
| 9 | Second display, mixed Retina | Apple's selection on both, correct capture | NOT VERIFIED (only one display available) |
| 10 | Full-screen app / other Space | Apple's selection appears there | NOT VERIFIED |
| 11 | Sleep during a selection, wake | Selection cancelled; shortcut still works | NOT VERIFIED |
| 12 | Change shortcut in settings; try a taken one | New one works; taken one rejected with message | NOT VERIFIED |
| 13 | Log out / in | MacText starts in background (login item) | NOT VERIFIED |
| 14 | Open MacText again while running | Settings window | NOT VERIFIED |
| 15 | Gatekeeper "Open Anyway" on another Mac (not notarized) | App opens after confirmation | NOT VERIFIED |
