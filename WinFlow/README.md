# WinFlow

**Convert, edit and act on files right from a drag in File Explorer — a native Windows app built on MacFlow's ideas.**

Start dragging files, hold **Shift**, **Ctrl** or **Alt**, and a radial menu appears at the pointer. Drop on a segment and WinFlow does the real work: converts the file, opens a tool with a live preview, or copies, moves, shares or shelves it. Results are always new, verified files; originals are never changed.

| | |
|---|---|
| **Shift — Convert** | Images, video, audio, documents, tables, data, subtitles, archives and PDFs to the formats that make sense for them. |
| **Ctrl — Tools** | Crop (frame, ratios, exact pixels), Rotate (lossless for JPEG), Enhance (eight sliders with live preview), Metadata (view, edit, remove GPS, clean), Compress (honest target sizes), Resize, Background, Make PDF; video and audio trim, compress, speed, volume, normalise, fade, …; PDF merge, split, pages, rotate, watermark, page numbers, protect, unlock; archive extract and test; JSON/XML pretty/minify; subtitle shift. |
| **Alt — Actions** | Windows Share, Float (file shelf), Copy to…, Move to…, Copy Path, Explorer, Terminal, Shortcut. |

See [docs/INSTALL.md](docs/INSTALL.md) to install and use it.

## How it works

- **No hooks.** WinFlow learns only when the left mouse button goes down or up (Raw Input). Only while it is held does it look at Shift, Ctrl and Alt. It never sees typing and cannot block input.
- **Real files from Explorer.** When a modifier is held during a drag, an invisible drop target appears under the pointer and File Explorer hands over the dragged files through standard OLE drag & drop (CF_HDROP). Only then does the menu appear.
- **Safe drops.** WinFlow only ever answers Copy or None — never Move — so Explorer can never delete a source because of WinFlow. While a menu is open, releasing outside a segment does nothing.
- **Transactional results.** Every result is written to a hidden temporary file next to the destination, checked (decoded, probed or re-read) and only then renamed to a free name. Nothing is ever overwritten; failures leave nothing behind.

## Quality

Every offered conversion and tool is covered by automated tests that check the **content** of the result (pixels, page counts, streams and durations, words, file hashes), not just that a file exists — on real Windows, in CI:

- **Unit tests** for the core (formats, file recognition, naming, safe output, transfers, radial layout, paging, settings).
- **Engine tests**: every conversion route in [docs/conversion-matrix.md](docs/conversion-matrix.md), every tool.
- **End-to-end tests** against the real File Explorer with real mouse and keyboard input: convert, cancel, Esc, drop outside, no modifier, paging, every action, the tool popups, the settings — once with the build and once with the **installed** app using only its bundled engines.

Details: [docs/TEST_REPORT.md](docs/TEST_REPORT.md) · Limitations: [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) · Libraries and licences: [docs/LICENSES.md](docs/LICENSES.md) · Analysis and decisions: [docs/PHASE1-ANALYSIS.md](docs/PHASE1-ANALYSIS.md)

## Building

```powershell
cd WinFlow
dotnet build WinFlow.slnx -c Release              # also builds on macOS/Linux (no run)
dotnet test tests/WinFlow.Core.Tests
dotnet test tests/WinFlow.Engines.Tests           # needs ffmpeg, 7-Zip and qpdf on PATH
dotnet publish src/WinFlow.App -c Release -r win-x64 --self-contained -o artifacts/publish
./packaging/fetch-tools.ps1 -Out artifacts/publish  # pinned, SHA-256-checked engines
iscc packaging/WinFlow.iss                          # installer (Inno Setup 6)
```

The GitHub workflow `.github/workflows/winflow.yml` does all of this on Windows and runs the Explorer tests.

| Folder | Contents |
|---|---|
| `src/WinFlow.Core` | Formats, file recognition, naming, safe output, transfers, radial geometry and paging, settings |
| `src/WinFlow.Engines` | Conversion engines and tools (ImageMagick, FFmpeg, PDFium, PdfPig, qpdf, SharpCompress/7-Zip, documents, data, subtitles) |
| `src/WinFlow.App` | WPF app: drag detection, radial menu, popups, shelf, notices, settings, tray |
| `tests/` | Unit, engine and end-to-end tests |
| `packaging/` | Pinned engines, installer |

## Privacy

Everything runs locally. WinFlow makes no network connections. Settings live in `%LOCALAPPDATA%\WinFlow`.

## Licence

MIT — see [LICENSE](LICENSE). Bundled engines keep their own licences ([docs/LICENSES.md](docs/LICENSES.md)).
