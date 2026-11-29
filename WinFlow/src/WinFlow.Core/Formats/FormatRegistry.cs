namespace WinFlow.Core.Formats;

/// <summary>All formats WinFlow recognises (taken from MacFlow's registry).</summary>
public static class FormatRegistry
{
    private static FileFormat F(string id, string label, string name, string[] exts, FileFamily family,
                                bool alpha = false, bool animation = false, bool multipage = false, bool lossless = false)
        => new(id, label, name, exts, family, alpha, animation, multipage, lossless);

    public static readonly IReadOnlyList<string> RawExtensions =
        ["cr2", "cr3", "nef", "nrw", "arw", "srf", "sr2", "dng", "raf", "orf", "rw2", "pef", "srw", "x3f", "3fr", "iiq", "erf", "kdc", "mrw"];

    public static readonly IReadOnlyList<FileFormat> All =
    [
        // Images
        F("jpg", "JPG", "JPEG", ["jpg", "jpeg", "jpe", "jfif"], FileFamily.Image),
        F("png", "PNG", "PNG", ["png"], FileFamily.Image, alpha: true, animation: true, lossless: true),
        F("heic", "HEIC", "HEIC", ["heic", "heif", "hif"], FileFamily.Image, alpha: true),
        F("webp", "WEBP", "WebP", ["webp"], FileFamily.Image, alpha: true, animation: true),
        F("tiff", "TIFF", "TIFF", ["tiff", "tif"], FileFamily.Image, alpha: true, multipage: true, lossless: true),
        F("avif", "AVIF", "AVIF", ["avif"], FileFamily.Image, alpha: true),
        F("bmp", "BMP", "BMP", ["bmp", "dib"], FileFamily.Image, lossless: true),
        F("gif", "GIF", "GIF", ["gif"], FileFamily.Image, alpha: true, animation: true),
        F("jp2", "JP2", "JPEG 2000", ["jp2", "j2k", "jpf", "jpx", "jpm"], FileFamily.Image, alpha: true),
        F("jxl", "JXL", "JPEG XL", ["jxl"], FileFamily.Image, alpha: true),
        F("ico", "ICO", "Windows Icon", ["ico"], FileFamily.Image, alpha: true),
        F("icns", "ICNS", "Apple Icon", ["icns"], FileFamily.Image, alpha: true),
        F("psd", "PSD", "Photoshop", ["psd"], FileFamily.Image, alpha: true),
        F("tga", "TGA", "Targa", ["tga"], FileFamily.Image, alpha: true),
        F("exr", "EXR", "OpenEXR", ["exr"], FileFamily.Image, alpha: true),
        F("svg", "SVG", "SVG", ["svg"], FileFamily.Image, alpha: true),
        F("raw", "RAW", "Camera RAW", [.. RawExtensions], FileFamily.Image),
        // PDF
        F("pdf", "PDF", "PDF", ["pdf"], FileFamily.Pdf, multipage: true),
        // Video
        F("mp4", "MP4", "MPEG-4 Video", ["mp4"], FileFamily.Video),
        F("mov", "MOV", "QuickTime Movie", ["mov", "qt"], FileFamily.Video),
        F("m4v", "M4V", "M4V Video", ["m4v"], FileFamily.Video),
        F("mkv", "MKV", "Matroska Video", ["mkv"], FileFamily.Video),
        F("webm", "WEBM", "WebM Video", ["webm"], FileFamily.Video),
        F("avi", "AVI", "AVI Video", ["avi"], FileFamily.Video),
        F("wmv", "WMV", "Windows Media Video", ["wmv"], FileFamily.Video),
        F("mpeg", "MPEG", "MPEG Video", ["mpg", "mpeg", "m2v", "vob"], FileFamily.Video),
        F("3gp", "3GP", "3GPP Video", ["3gp", "3g2"], FileFamily.Video),
        F("ts", "TS", "MPEG Transport Stream", ["ts", "mts", "m2ts"], FileFamily.Video),
        F("flv", "FLV", "Flash Video", ["flv"], FileFamily.Video),
        F("ogv", "OGV", "Ogg Video", ["ogv"], FileFamily.Video),
        // Audio
        F("mp3", "MP3", "MP3", ["mp3"], FileFamily.Audio),
        F("m4a", "M4A", "AAC (M4A)", ["m4a", "m4b", "m4r"], FileFamily.Audio),
        F("aac", "AAC", "AAC (ADTS)", ["aac", "adts"], FileFamily.Audio),
        F("wav", "WAV", "WAVE", ["wav", "wave"], FileFamily.Audio, lossless: true),
        F("flac", "FLAC", "FLAC", ["flac"], FileFamily.Audio, lossless: true),
        F("aiff", "AIFF", "AIFF", ["aiff", "aif", "aifc"], FileFamily.Audio, lossless: true),
        F("caf", "CAF", "Core Audio", ["caf"], FileFamily.Audio),
        F("ogg", "OGG", "Ogg Vorbis", ["ogg", "oga"], FileFamily.Audio),
        F("opus", "OPUS", "Opus", ["opus"], FileFamily.Audio),
        F("wma", "WMA", "Windows Media Audio", ["wma"], FileFamily.Audio),
        F("amr", "AMR", "AMR", ["amr", "awb"], FileFamily.Audio),
        F("ape", "APE", "Monkey's Audio", ["ape"], FileFamily.Audio, lossless: true),
        F("mka", "MKA", "Matroska Audio", ["mka"], FileFamily.Audio),
        F("ac3", "AC3", "Dolby Digital", ["ac3", "eac3", "ec3"], FileFamily.Audio),
        // Documents
        F("txt", "TXT", "Plain Text", ["txt", "text"], FileFamily.Document),
        F("md", "MD", "Markdown", ["md", "markdown", "mdown", "mkd"], FileFamily.Document),
        F("html", "HTML", "HTML", ["html", "htm", "xhtml"], FileFamily.Document),
        F("rtf", "RTF", "Rich Text", ["rtf"], FileFamily.Document),
        F("docx", "DOCX", "Word Document", ["docx", "docm"], FileFamily.Document),
        F("doc", "DOC", "Word 97 Document", ["doc"], FileFamily.Document),
        F("odt", "ODT", "OpenDocument Text", ["odt"], FileFamily.Document),
        F("epub", "EPUB", "EPUB", ["epub"], FileFamily.Ebook),
        // Spreadsheets
        F("csv", "CSV", "Comma-Separated Values", ["csv"], FileFamily.Spreadsheet),
        F("tsv", "TSV", "Tab-Separated Values", ["tsv", "tab"], FileFamily.Spreadsheet),
        F("xlsx", "XLSX", "Excel Workbook", ["xlsx", "xlsm"], FileFamily.Spreadsheet),
        F("xls", "XLS", "Excel 97 Workbook", ["xls"], FileFamily.Spreadsheet),
        F("ods", "ODS", "OpenDocument Spreadsheet", ["ods"], FileFamily.Spreadsheet),
        // Presentations
        F("pptx", "PPTX", "PowerPoint", ["pptx"], FileFamily.Presentation),
        F("ppt", "PPT", "PowerPoint 97", ["ppt"], FileFamily.Presentation),
        F("odp", "ODP", "OpenDocument Presentation", ["odp"], FileFamily.Presentation),
        // Subtitles
        F("srt", "SRT", "SubRip", ["srt"], FileFamily.Subtitle),
        F("vtt", "VTT", "WebVTT", ["vtt"], FileFamily.Subtitle),
        F("sbv", "SBV", "YouTube SBV", ["sbv"], FileFamily.Subtitle),
        F("ass", "ASS", "Advanced SubStation", ["ass", "ssa"], FileFamily.Subtitle),
        F("lrc", "LRC", "Lyrics", ["lrc"], FileFamily.Subtitle),
        // Archives
        F("zip", "ZIP", "ZIP Archive", ["zip"], FileFamily.Archive),
        F("7z", "7Z", "7-Zip Archive", ["7z"], FileFamily.Archive),
        F("rar", "RAR", "RAR Archive", ["rar"], FileFamily.Archive),
        F("tar", "TAR", "Tar Archive", ["tar"], FileFamily.Archive),
        F("tgz", "TAR.GZ", "Gzipped Tar", ["tar.gz", "tgz"], FileFamily.Archive),
        F("tbz2", "TAR.BZ2", "Bzip2 Tar", ["tar.bz2", "tbz2", "tbz"], FileFamily.Archive),
        F("txz", "TAR.XZ", "XZ Tar", ["tar.xz", "txz"], FileFamily.Archive),
        F("gz", "GZ", "Gzip", ["gz"], FileFamily.Archive),
        F("bz2", "BZ2", "Bzip2", ["bz2"], FileFamily.Archive),
        F("xz", "XZ", "XZ", ["xz"], FileFamily.Archive),
        F("cab", "CAB", "Cabinet Archive", ["cab"], FileFamily.Archive),
        F("iso", "ISO", "Disk Image (ISO)", ["iso"], FileFamily.Archive),
        // Structured data
        F("json", "JSON", "JSON", ["json"], FileFamily.StructuredData),
        F("yaml", "YAML", "YAML", ["yaml", "yml"], FileFamily.StructuredData),
        F("xml", "XML", "XML", ["xml"], FileFamily.StructuredData),
        F("plist", "PLIST", "Property List", ["plist"], FileFamily.StructuredData),
        // Folder
        F("folder", "FOLDER", "Folder", [], FileFamily.Folder),
    ];

    private static readonly Dictionary<string, FileFormat> ById = All.ToDictionary(f => f.Id, StringComparer.OrdinalIgnoreCase);

    public static FileFormat? Get(string id) => ById.GetValueOrDefault(id);

    public static FileFormat Require(string id) => ById.TryGetValue(id, out var f) ? f : throw new KeyNotFoundException($"Unknown format {id}");

    /// <summary>Format for a file name by extension (longest match: "tar.gz" before "gz").</summary>
    public static FileFormat? ByExtension(string fileName)
    {
        var name = Path.GetFileName(fileName).ToLowerInvariant();
        FileFormat? best = null;
        var bestLength = 0;
        foreach (var format in All)
        {
            foreach (var ext in format.Extensions)
            {
                if (ext.Length > bestLength && name.EndsWith("." + ext, StringComparison.Ordinal))
                {
                    best = format;
                    bestLength = ext.Length;
                }
            }
        }
        return best;
    }
}
