namespace WinFlow.Core.Formats;

/// <summary>File families, as in MacFlow.</summary>
public enum FileFamily { Image, Video, Audio, Pdf, Document, Spreadsheet, Presentation, Subtitle, Archive, StructuredData, Ebook, Folder, Unknown }

/// <summary>A file format WinFlow knows. IDs match MacFlow's registry.</summary>
public sealed record FileFormat(
    string Id,
    string Label,
    string DisplayName,
    IReadOnlyList<string> Extensions,
    FileFamily Family,
    bool Alpha = false,
    bool Animation = false,
    bool Multipage = false,
    bool Lossless = false)
{
    /// <summary>Preferred extension for new files (first in the list).</summary>
    public string PrimaryExtension => Extensions.Count > 0 ? Extensions[0] : "";
}

/// <summary>Support level of a conversion or tool (MacFlow's scheme).</summary>
public enum SupportStatus
{
    /// <summary>Implemented, tested with real files, content checked.</summary>
    Verified,
    /// <summary>Works, with a documented restriction shown to the user.</summary>
    Limited,
    /// <summary>A lossy reconstruction; the user confirms first.</summary>
    BestEffort,
    /// <summary>Not offered.</summary>
    Unavailable,
}
