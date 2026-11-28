# MacText 1.0.1 — manual test checklist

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
| Overlay appears on every screen in < 100 ms | VERIFIED (1 screen) | 2.2–8.3 ms measured; level screenSaver, all Spaces + full-screen auxiliary |
| No dimming, no guide lines; system screenshot crosshair (hotspot 15,15) | VERIFIED | `OverlayLookTests`: max alpha outside the selection ≤ 1/255; cursor loaded from the system's `screenshotselection` resource |
| Copy path speed after warm-up (capture + accurate OCR) | VERIFIED | line 135–261 ms, 900×400 pt 307–327 ms, full screen 338–372 ms (`BenchmarkTests`) |
| Copy does not wait for document analysis | VERIFIED | `testCopyPathDoesNotWaitForDocumentAnalysis`; structure added afterwards (`testDocumentStructureAfterwards`) |
| Drag → correct global rect; overlay gone before capture | VERIFIED | synthesised mouse events |
| Esc, right-click, 2×1 pt selection cancel; repeated trigger ignored | VERIFIED | synthesised events |
| Real ScreenCaptureKit capture of another app's window, own overlay excluded | VERIFIED | captured text "Probe Größe 4711", no "OVERLAY"/"SECRET" |

## Manual (needs a person)

| # | Step | Expected | Status |
|---|---|---|---|
| 1 | First launch from /Applications | Permission popup (no permission) | NOT VERIFIED |
| 2 | Open System Settings → allow → Restart MacText | MacText relaunches, "MacText is ready" notice | NOT VERIFIED |
| 3 | Press ⇧⌘T with real keyboard | Screenshot crosshair, screen not dimmed | NOT VERIFIED |
| 4 | Drag over text with real mouse | "Text copied" notice right after letting go; ⌘V pastes plain text | NOT VERIFIED |
| 5 | Drag over empty area | "No text found"; clipboard unchanged | NOT VERIFIED |
| 6 | Click Show | Result panel; modes, Tab/arrows, ⌘C, Esc | NOT VERIFIED |
| 7 | Restore Previous Clipboard | Previous content back (e.g. an image) | NOT VERIFIED (logic VERIFIED in tests) |
| 8 | Translate | System translation sheet, replaces text | NOT VERIFIED |
| 9 | Second display, mixed Retina | Overlay on both, correct capture | NOT VERIFIED (only one display available) |
| 10 | Full-screen app / other Space | Overlay appears there without switching Space | NOT VERIFIED |
| 11 | Sleep with overlay open, wake | Overlay cancelled; shortcut still works | NOT VERIFIED |
| 12 | Change shortcut in settings; try a taken one | New one works; taken one rejected with message | NOT VERIFIED |
| 13 | Log out / in | MacText starts in background (login item) | NOT VERIFIED |
| 14 | Open MacText again while running | Settings window | NOT VERIFIED |
| 15 | Gatekeeper "Open Anyway" on another Mac (not notarized) | App opens after confirmation | NOT VERIFIED |
