using System.IO.Compression;
using System.Text;
using ExcelDataReader;

namespace WorksThere.Core;

/// <summary>Reads Excel, CSV and TSV files row by row.</summary>
internal static class SheetReader
{
    private const int MostRows = 1_048_576; // Excel's own limits.
    private const int MostColumns = 16_384;
    private const int LongestText = 1_000_000; // Bytes. A cell can have 32,767 letters, and each takes a few bytes.
    // The texts are all in memory at once. The sheets are read bit by bit.
    private const long LargestTexts = 500 * Destination.Megabyte;
    private const long LargestSheets = 3_000 * Destination.Megabyte;

    // Older Excel files use Windows' own letters, which .NET only knows after this.
    static SheetReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static IExcelDataReader Open(string path, CancellationToken cancel = default)
    {
        var isWorkbook = Path.GetExtension(path).ToLowerInvariant() is not (".csv" or ".tsv");
        if (isWorkbook)
            CheckSize(path, cancel);
        var file = File.OpenRead(path);
        if (isWorkbook)
            return ExcelReaderFactory.CreateReader(file);
        return ExcelReaderFactory.CreateCsvReader(file, new()
        {
            FallbackEncoding = Encoding.GetEncoding(1252),
            AutodetectSeparators = Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? ['\t'] : [',', ';', '\t', '|'],
        });
    }

    /// <summary>
    /// Refuses a small file that unpacks into an endless one, which would use up the PC's memory. The sizes written in
    /// a zip can be wrong, so this unpacks everything once without keeping it.
    /// </summary>
    private static void CheckSize(string path, CancellationToken cancel)
    {
        using var file = File.OpenRead(path);
        Span<byte> start = stackalloc byte[2];
        if (file.ReadAtLeast(start, 2, throwOnEndOfStream: false) < 2 || !start.SequenceEqual("PK"u8))
            return; // The older kind isn't compressed.
        file.Position = 0;
        using var zip = OpenZip(file);
        var buffer = new byte[1 << 16];
        var (texts, sheets) = (LargestTexts, LargestSheets);
        foreach (var entry in zip.Entries)
        {
            var isXml = Path.GetExtension(entry.FullName).Equals(".xml", StringComparison.OrdinalIgnoreCase);
            if (!isXml && !entry.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                continue; // Pictures and such are never opened.
            var isSheet = entry.FullName.Contains("sheets/", StringComparison.OrdinalIgnoreCase);
            using var stream = entry.Open();
            long text = 0;
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                ref var left = ref isSheet ? ref sheets : ref texts;
                left -= count;
                // Text without a single tag in between is one cell.
                var tag = buffer.AsSpan(0, count).IndexOf((byte)'<');
                text += tag < 0 ? count : tag;
                if (left < 0 || (isXml && text > LongestText))
                    throw new DocumentException("This spreadsheet is too large to convert.");
                if (tag >= 0)
                    text = count - 1 - buffer.AsSpan(0, count).LastIndexOf((byte)'<');
            }
        }
    }

    private static ZipArchive OpenZip(Stream file)
    {
        try
        {
            return new(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            throw new DocumentException("This file is damaged, or its name has the wrong ending.");
        }
    }

    /// <summary>The names of the sheets that have something in them.</summary>
    public static IReadOnlyList<string> NamesOf(string path, CancellationToken cancel)
    {
        using var reader = Open(path, cancel);
        List<string> names = [];
        do
        {
            if (Rows(reader, cancel).Any())
                names.Add(reader.Name ?? "");
        }
        while (reader.NextResult());
        return names;
    }

    /// <summary>The rows of the current sheet, without empty ones at the end.</summary>
    public static IEnumerable<object?[]> Rows(IExcelDataReader reader, CancellationToken cancel)
    {
        // One cell that claims to be in row two billion would fill the memory with empty rows.
        if (reader.FieldCount > MostColumns || reader.RowCount > MostRows)
            throw new DocumentException("This has more rows or columns than an Excel file can hold.");
        var empty = 0;
        while (reader.Read())
        {
            cancel.ThrowIfCancellationRequested();
            var row = new object?[reader.FieldCount];
            for (var i = 0; i < row.Length; i++)
                row[i] = reader.GetCellError(i) is { } error ? NameOf(error) : reader.GetValue(i);
            if (row.All(c => c is null or ""))
            {
                empty++;
                continue;
            }
            for (; empty > 0; empty--)
                yield return [];
            yield return row;
        }
    }

    private static string NameOf(CellError error) => error switch
    {
        CellError.DIV0 => "#DIV/0!",
        CellError.NA => "#N/A",
        CellError.NAME => "#NAME?",
        CellError.NULL => "#NULL!",
        CellError.NUM => "#NUM!",
        CellError.REF => "#REF!",
        CellError.VALUE => "#VALUE!",
        _ => "#ERROR",
    };
}
