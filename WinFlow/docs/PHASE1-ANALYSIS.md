# WinFlow — Phase 1: analysis and decisions

## Baseline of the existing projects (read-only)

Recorded before any WinFlow file was created (Sun Nov 29 12:18:46 CET 2026):

| Project | Files | Evidence |
|---|---|---|
| MacFlow | 70 | [baseline/MacFlow-sources.sha256](baseline/MacFlow-sources.sha256) (SHA-256 of every file, build folders excluded) |
| MacText | 32 | [baseline/MacText-sources.sha256](baseline/MacText-sources.sha256) |
| Git | HEAD `f274f19` on `master` | [baseline/git-head.txt](baseline/git-head.txt) |

The installed apps (`/Applications/MacFlow.app`, `/Applications/MacText.app`) and their preferences were hashed as well (kept outside the repository). The final report compares everything again.

WinFlow lives only in `WinFlow/`. The one file outside it is `.github/workflows/winflow.yml`: GitHub only runs workflows from that folder. It is a new file, changes nothing that existed and only runs for changes under `WinFlow/`.

## MacFlow as the functional reference

Read from MacFlow's sources and its own verification reports (`MacFlow/docs/conversion-matrix.txt`, `tool-matrix.txt`):

- **Radial menu** with three modes (⇧ Convert, ⌘ Tools, ⌃ Actions), 7–8 segments per page, MORE/BACK paging, centre = cancel, orange/blue accent, spring animations (response 0.3, damping 0.78), ring radius 128/57, 3.5 px gaps.
- **Formats:** 88 formats in 12 families (images incl. HEIC/AVIF/JXL/RAW/SVG/PSD, PDF, video, audio, documents, spreadsheets, presentations, subtitles, archives, structured data, e-books, folders), recognised by content.
- **Conversions:** about 400 tested source → target pairs with VERIFIED / LIMITED / BEST EFFORT status.
- **Tools (37):** image (compress, metadata, edit/adjust, crop, rotate, redact, background, resize, remove background, read QR, annotate, make PDF), video (compress, trim, rotate, mute, extract audio, snapshot, speed), audio (trim, volume, fade, channels), PDF (compress, pages, metadata, protect, watermark, page numbers, OCR, split, merge, extract text), archives (extract, contents, test), data (pretty-print, minify), subtitles (shift timing).
- **Actions:** AirDrop, Float (shelf), Copy, Move, Copy Path, Terminal.
- **Safety:** results are new files ("Name (2).ext"), never overwrite; transactional output; verification of every result; honest status labels.

## Windows environment

- No Windows on the development Mac (no VM, no Wine). Decision (user): **build and test on GitHub's Windows machines** (Windows Server 2025, build 26100 — the Windows 11 24H2 code base with the Windows 11 shell).
- Verified on the runner: interactive desktop session, Explorer running, synthetic input via SendInput works, screenshots work (1024×768).
- .NET 10 SDK locally (cross-compiles WPF) and on the runner.

## Technology decisions

| Topic | Decision | Reason |
|---|---|---|
| UI | **WPF on .NET 10** (Fluent theme, Win32 interop) | Per-pixel transparent, round, non-activating windows for the radial menu; mature OLE drop target; compiles on macOS too (fast checks). WinUI 3 has no per-pixel transparent windows and its XAML compiler only runs on Windows. |
| Drag detection | **Raw Input** (RIDEV_INPUTSINK) for the left button only; modifiers read with GetAsyncKeyState only while the button is held | No global hooks, no keyboard monitoring; nothing can be blocked or changed. |
| File data | **OLE drag & drop** (IDropTarget, CF_HDROP) on WinFlow's own window under the pointer | Explorer itself hands over the real file paths; no simulation. |
| Safety | Drop effect only Copy/Link/None, never Move; full-screen catch surface while the menu is open | Explorer never deletes a source because of WinFlow; releasing outside a segment does nothing. |
| Output | Temp file in the target folder → verify → atomic rename to a free name | No partial files, no overwrites, success only after verification. |

## Phase 2 result

The prototype was proven on a real Windows desktop with the real Explorer (see `docs/TEST_REPORT.md` and the CI artifacts): Shift-drag of a file opens the menu, a drop on "JPG" creates a valid JPEG, and cancelling, releasing outside, Esc and a drag without a modifier change nothing.
