namespace WorksThere.Core;

/// <summary>What spreadsheets can become.</summary>
public enum SheetFormat
{
    Excel,
    Csv,
}

/// <summary>What text files and ebooks can become.</summary>
public enum TextFormat
{
    Html,
    Markdown,
    Epub,
    PlainText,
}

public static class DocumentFormats
{
    public static IReadOnlyList<string> SheetExtensions { get; } = [".xlsx", ".xlsm", ".xlsb", ".xls", ".csv", ".tsv"];
    public static IReadOnlyList<string> TextExtensions { get; } = [".md", ".markdown", ".html", ".htm", ".epub", ".txt"];

    /// <summary>Word and PowerPoint files, and the ones LibreOffice makes.</summary>
    public static IReadOnlyList<string> OfficeExtensions { get; } = [".docx", ".doc", ".docm", ".rtf", ".odt", ".pptx", ".ppt", ".pptm", ".ppsx", ".odp"];

    public static string ExtensionFor(SheetFormat format) => format == SheetFormat.Csv ? ".csv" : ".xlsx";

    public static string ExtensionFor(TextFormat format) => format switch
    {
        TextFormat.Markdown => ".md",
        TextFormat.Epub => ".epub",
        TextFormat.PlainText => ".txt",
        _ => ".html",
    };

    /// <summary>What Microsoft Office made of these kinds in 2007, or null for files that aren't an older kind.</summary>
    internal static string? NewerKindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xls" or ".xlsb" => ".xlsx",
        ".doc" or ".rtf" or ".odt" => ".docx",
        ".ppt" or ".odp" => ".pptx",
        _ => null,
    };

    /// <summary>True when a file ending means the kind that <paramref name="extension"/> stands for.</summary>
    internal static bool IsKind(string path, string extension) => (Path.GetExtension(path).ToLowerInvariant(), extension) switch
    {
        (".htm", ".html") or (".markdown", ".md") => true,
        var (own, wanted) => own == wanted,
    };

    internal static bool Has(this IReadOnlyList<string> extensions, string path) =>
        extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
