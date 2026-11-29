# WinFlow — known limitations

WinFlow only offers what it has verified. Everything below is either **not offered** (hidden in the menus) or **offered but not verified end to end**, with the reason.

## Test environment

- All automated tests run on GitHub's **Windows Server 2025** machines (build 26100 — the Windows 11 24H2 code base with the Windows 11 shell and File Explorer), one monitor at 1024×768, 100 % scaling. The Explorer tests use real mouse and keyboard input (SendInput) and UI Automation.
- **Not tested:** a physical Windows 11 or Windows 10 PC, several monitors, scaling other than 100 % (per-monitor DPI support is implemented), Windows on Arm (the x64 build runs under emulation), elevated (administrator) Explorer windows (Windows blocks drag & drop from them into normal apps), drag sources other than File Explorer.

## Not offered (no reliable engine or no real test file)

| Item | Reason |
|---|---|
| HEIC/HEIF **output** | The HEVC encoder is not freely redistributable; reading HEIC works. |
| ICNS (Apple icons) | Not supported by the image engine on Windows. |
| Camera RAW input | No redistributable test file; untested routes are not offered. |
| XLS (Excel 97) input | Readable by the library, but no real Excel 97 test file could be made here. |
| RAR, CAB, ISO input | No test files (RAR is proprietary); not offered. |
| APE, AMR, OGV input | No encoder to create test files; not offered. |
| DOC, PPT, PPTX, ODP, ODS, PAGES, KEY, NUMBERS, EPUB conversions | Need LibreOffice or Microsoft Office; WinFlow does not install either. |
| PDF → DOCX/HTML/Markdown | Only PDF → text and images are offered; reconstructing layouts was not reliable enough. |
| MacFlow tools not ported yet | Redact, Remove Background, Annotate, PDF metadata editing, video Crop/Split/Join, archive contents list. |

## Offered, with restrictions shown in the menu (LIMITED)

Each LIMITED route shows its restriction in the radial menu and the status notice, for example: animated GIF to JPEG keeps the first frame; documents keep text, headings, lists and tables but not fonts, colours or pictures; video to WebM is re-encoded; PDF compression is lossless only (pictures are not downsampled). The full list is in `conversion-matrix.md`.

## Offered but not verified end to end

| Feature | What is verified | What is not |
|---|---|---|
| Share | Code path; it uses Windows' own share sheet | Opening the sheet was not automated (Windows' share UI is not scriptable on the test machines). |
| Explorer (reveal) action | Runs without error | That the right items end up selected. |
| PDF tools (merge, split, pages, rotate, protect, unlock, watermark, page numbers, images, compress) | Engine tests on Windows with real PDFs | Not driven through the radial menu in the Explorer tests. |
| Video tools except volume | Engine tests with real media | Not driven through the radial menu in the Explorer tests. |
| Tray icon menu | Created at start | Clicking its menu items was not automated. |
| Recognize Text (OCR) | Image OCR through Windows' own recogniser in the Explorer tests | PDF OCR is engine-tested only indirectly (same code path per rendered page); results depend on the OCR languages installed in Windows. |

## Other notes

- **Not code-signed.** Windows SmartScreen may warn on first start ("More info" → "Run anyway"). There is no certificate in this project, and none was invented.
- WinFlow uses **Shift, Ctrl and Alt** while dragging, like Explorer itself (move / copy / shortcut). While a WinFlow menu is open, WinFlow takes the drop: releasing outside a segment does nothing at all.
- Releasing **Alt** alone can highlight a menu bar in the window below (normal Windows behaviour); press Esc or click.
