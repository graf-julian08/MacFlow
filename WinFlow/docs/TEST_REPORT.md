# WinFlow 1.0.0 — test report

All results below come from GitHub Actions run **46294512210** on **Windows Server 2025 (build 26100, Windows 11 shell)**, 29 Nov 2026. Nothing in this report is an estimate; anything not executed is listed under "not verified".

## Summary

| Suite | Tests | Result |
|---|---|---|
| Unit tests (core: formats, recognition, naming, safe output, transfers, radial geometry and paging, settings) | 48 | 48 passed |
| Engine tests (every conversion route and every tool, content checked) | 517 | 517 passed |
| End-to-end, real File Explorer, build output | 23 | 23 passed |
| End-to-end, real File Explorer, **installed** app with only its bundled engines (FFmpeg, qpdf, 7-Zip removed from PATH) | 23 | 23 passed |
| Installer: silent per-user install, run, uninstall (program, autostart entry and settings removed) | 1 | passed |
| Bundled engines: download → SHA-256 check against `packaging/tools.lock.json` | 3 | 3 verified |

Also verified on macOS during development (same engine tests, cross-platform engines): 516 of 517 engine tests run locally; the qpdf-based PDF tool tests ran on Windows only.

## How content is checked

- **Images:** decoded again; format by signature, exact size, pixel colours on both halves of a red/blue test picture; animation and pages counted.
- **Audio/video:** ffprobe streams, codecs, size and duration; first video frame pixels; lossless audio compared sample by sample (SHA-256 of decoded PCM); loudness and volume measured.
- **Documents:** every word of the source must be in the result; headings, list kinds and levels, tables, bold/italic/links checked; Word files pass the Open XML validator with 0 errors; ODT package rules checked.
- **Data and tables:** parsed again; values, quoting, line breaks, umlauts, types (JSON ↔ YAML round trip).
- **Archives:** every file compared by SHA-256 after extraction with an independent tool (7-Zip); zip-slip, password and corrupt archives refused.
- **PDF:** page counts, rendered pixels, extracted text, rotation, encryption.
- **Always:** the original is unchanged (hash), no temporary files are left, existing files are never overwritten, corrupt/empty input and cancellation leave nothing behind, the original is not left open.

## End-to-end tests with the real File Explorer

Real mouse and keyboard input (SendInput), real OLE drag & drop from Explorer, UI Automation for windows and dialogs.

| Scenario | Build | Installed | Result |
|---|---|---|---|
| `convert_png_to_jpg` | PASS | PASS | JPEG 320x200 written, original unchanged |
| `drop_on_center_cancels` | PASS | PASS | 'drag-ended-without-drop', no action, folder and original unchanged |
| `drop_outside_does_nothing` | PASS | PASS | 'drag-ended-without-drop', no action, folder and original unchanged |
| `escape_cancels_drag` | PASS | PASS | 'drag-ended-without-drop', no action, folder and original unchanged |
| `drag_without_modifier_shows_nothing` | PASS | PASS | no menu, Explorer behaved normally |
| `mode_switch_and_copy_path` | PASS | PASS | Convert → Actions switch, path on the clipboard |
| `two_files_to_bmp` | PASS | PASS | two BMP files with the right sizes |
| `more_page_to_ico` | PASS | PASS | MORE → page 2 (locked), ICO 256x256 written |
| `action_shortcut` | PASS | PASS | real .lnk pointing to the file |
| `action_copy_to` | PASS | PASS | copied, verified, original kept, nothing overwritten |
| `action_move_to` | PASS | PASS | moved, verified, original removed, nothing overwritten |
| `action_float_and_drag_out` | PASS | PASS | shelf holds the file; dragged into Explorer as a copy, original kept |
| `action_terminal` | PASS | PASS | Opened… started (OpenConsole) |
| `tool_crop` | PASS | PASS | 200×120 crop written |
| `tool_rotate` | PASS | PASS | rotated 90° (300×120 → 120×300) |
| `tool_enhance` | PASS | PASS | brightness +60 applied (measured) |
| `tool_metadata` | PASS | PASS | author written (read back via WIC), original unchanged |
| `tool_compress` | PASS | PASS | 965 KB → 179 KB |
| `tool_volume_options_panel` | PASS | PASS | +6 dB measured (peak 0.100 → 0.199) |
| `tool_ocr_windows` | PASS | PASS | Windows OCR recognised "WinFIow Recognition 2026" |
| `settings_remap_modifiers` | PASS | PASS | Alt remapped to Convert and back to the defaults |
| `autostart_and_settings_file` | PASS | PASS | per-user autostart entry and valid settings file |
| `process_alive_and_explorer_responsive` | PASS | PASS | WinFlow running, Explorer responsive |

Screenshots of every step are attached to the workflow run (artifacts `e2e` and `e2e-installed`).

## Feature status

| Area | Status | Evidence |
|---|---|---|
| Explorer integration (Shift/Ctrl/Alt, menus, cancel, Esc, outside, no modifier, paging with lock, mode switch, several files) | VERIFIED | E2E (both runs) |
| Conversions (450 routes, see conversion-matrix.md) | VERIFIED / LIMITED as listed | Engine tests; PNG→JPG, PNG→BMP (2 files), PNG→ICO also E2E |
| Image tools: Crop, Rotate, Enhance, Metadata, Compress | VERIFIED | Engine tests + E2E through the popups |
| Image tools: Resize, Background, Clean Metadata, Make PDF, Read QR | VERIFIED (engine) | Engine tests; popups not driven in E2E |
| Recognize Text (OCR, images) | VERIFIED | E2E with Windows' OCR (result shown as "please check") |
| Audio tools | VERIFIED (engine) | Engine tests with measured levels; Volume also E2E through the popup |
| Video tools | VERIFIED (engine) | Engine tests (trim accuracy, rotation, mute, snapshot, speed, resize, compress) |
| PDF tools | VERIFIED (engine) | Engine tests on Windows with qpdf |
| Archive extract/test, JSON/XML pretty/minify, subtitle shift | VERIFIED (engine) | Engine tests |
| Actions: Copy Path, Copy to, Move to, Float (+ drag out to Explorer), Terminal, Shortcut | VERIFIED | E2E |
| Actions: Share, Explorer (reveal) | NOT VERIFIED end to end | see KNOWN_LIMITATIONS.md |
| Settings: modifier remapping, save, reset | VERIFIED | E2E through the settings window |
| Autostart (per user), settings file | VERIFIED | E2E (registry and file) |
| Installer, uninstall, bundled engines | VERIFIED | package job |
| Tray icon menu | NOT VERIFIED (created at start only) | |

## Not verified

See [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md): physical Windows 11/10 PCs, several monitors and DPI scaling other than 100 %, Windows on Arm, Share sheet, Explorer reveal selection, tray menu clicks, PDF/video tools through the radial menu, long-running background operation over days, Explorer restarts while a job runs.
