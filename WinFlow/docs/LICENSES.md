# WinFlow — libraries, engines and licences

WinFlow itself is MIT-licensed (see `LICENSE`). Every library and engine was chosen for a permissive licence and checked before use. Nothing is downloaded at run time; bundled tools are pinned to a version and checked against a SHA-256 hash when the installer is built (`packaging/tools.lock.json`).

## .NET libraries (NuGet, linked into WinFlow)

| Library | Version | Licence | Used for |
|---|---|---|---|
| Magick.NET-Q8-AnyCPU (ImageMagick 7.1.2) | 15.1.1 | Apache-2.0 (ImageMagick licence) | Image decoding/encoding: JPG, PNG, WebP, TIFF, AVIF, BMP, GIF, JPEG 2000, JPEG XL, ICO, PSD, TGA, EXR, SVG, HEIC (read) |
| ↳ native delegates inside Magick.NET | — | libheif/libde265 LGPL-3.0 (dynamic), libaom BSD-2, libwebp BSD-3, OpenJPEG BSD-2, libjxl BSD-3, OpenEXR BSD-3, librsvg LGPL-2.1, libraw LGPL-2.1/CDDL | Codecs used by ImageMagick |
| YamlDotNet | 18.1.0 | MIT | YAML |
| ExcelDataReader | 3.9.0 | MIT | Reading XLSX |
| ClosedXML | 0.105.1 | MIT | Writing XLSX |
| SharpCompress | 0.50.12 | MIT | Reading ZIP, 7Z, TAR, GZ, BZ2, XZ; writing TAR.BZ2 |
| PDFtoImage | 5.4.0 | MIT | Rendering PDF pages |
| ↳ PDFium (bblanchon.PDFium) | — | BSD-3-Clause / Apache-2.0 | PDF rendering engine |
| ↳ SkiaSharp | — | MIT | Page bitmaps |
| PdfPig | 0.1.16 | Apache-2.0 | PDF text extraction, PDF creation in tests |
| Markdig | 1.6.0 | BSD-2-Clause | Markdown |
| DocumentFormat.OpenXml | 3.5.1 | MIT | Word (DOCX) |
| HtmlAgilityPack | 1.13.1 | MIT | HTML |
| .NET 10 (System.IO.Compression, System.Formats.Tar, System.Text.Json, WPF, Windows Forms for the tray icon) | 10.0 | MIT | ZIP, TAR, GZip, JSON, user interface |
| xUnit, Microsoft.NET.Test.Sdk | — | Apache-2.0 / MIT | Tests only (not shipped) |

## Bundled command-line engines (separate programs, called with argument lists, never through a shell)

| Engine | Licence | Used for | Notes |
|---|---|---|---|
| FFmpeg 9.1 (gyan.dev essentials build) | GPL-3.0 (build includes x264/x265) | Audio and video | A separate executable, not linked: WinFlow's MIT code is not affected. The FFmpeg licence and a source link are shipped next to `ffmpeg.exe`. |
| 7-Zip 26.06 (7za) | LGPL-2.1 + unRAR restriction (not used) + BSD-3 | Writing 7Z and TAR.XZ | Separate executable. |
| qpdf 12.4.2 | Apache-2.0 | PDF tools: merge, split, pages, rotate, compress, protect, unlock, watermark/page-number overlays | Separate executable. |

## Rejected

| Library | Reason |
|---|---|
| **PDFsharp 6.5** | Re-licensed as **AGPL-3.0** with a commercial licence key ("The loaded license is not valid" at run time). Incompatible with an MIT app. Replaced by PDFium, PdfPig and qpdf. |
| iText | AGPL-3.0. |
| HEIC/HEVC encoders (x265 in ImageMagick, WIC HEVC extension) | Not freely redistributable / not installed by default. **HEIC output is therefore not offered**; HEIC input works. |
| LibreOffice, Pandoc | Too large (LibreOffice) or GPL with extra requirements; document conversion uses Windows' own components instead where possible. |
