**WinFlow 1.0.0** — the Windows version of MacFlow: start dragging files in File Explorer, hold **Shift**, **Ctrl** or **Alt**, and drop onto a segment of the radial menu.

- **Convert (Shift):** images (JPG, PNG, WebP, AVIF, TIFF, BMP, GIF, JPEG 2000, JPEG XL, ICO, PDF; HEIC, PSD, TGA, EXR, SVG as sources), video and audio (MP4, MOV, MKV, WebM, GIF, MP3, M4A, WAV, FLAC, AIFF, Opus, Ogg, …), documents (TXT, Markdown, HTML, Word, OpenDocument, RTF → each other and PDF), tables and data (CSV, TSV, Excel, JSON, YAML, XML), subtitles, archives (ZIP, 7Z, TAR, TAR.GZ/BZ2/XZ) and PDF (to images and text).
- **Tools (Ctrl):** popups with live previews — crop, rotate (lossless for JPEG), enhance, metadata (incl. GPS removal), compress, resize, background; OCR with Windows' text recognition, QR codes; video and audio trim, compress, speed, volume, normalise, fade, …; PDF merge, split, pages, rotate, watermark, page numbers, protect, unlock, images; archives; JSON/XML; subtitles.
- **Actions (Alt):** Windows Share, Float shelf, Copy to, Move to, Copy Path, Explorer, Terminal, Shortcut.
- Results are always new, verified files; originals are never changed or overwritten. No hooks, no network, no administrator rights.

**Install:** run `WinFlow-Setup-1.0.0.exe` (per user, no admin) or unzip the portable version. Not code-signed: SmartScreen may ask once (More info → Run anyway). Check the download against `SHA256SUMS.txt`.

**Requirements:** Windows 10 (2004) or Windows 11, 64-bit. FFmpeg, 7-Zip and qpdf are included (pinned versions, SHA-256 checked).

Tested on GitHub's Windows Server 2025 machines (Windows 11 shell) with real File Explorer automation; see `WinFlow/docs/TEST_REPORT.md` and `KNOWN_LIMITATIONS.md` in the repository. MacFlow and MacText are unchanged.
