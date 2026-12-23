using System.Text;
using ExcelDataReader;

namespace WorksThere.Core;

/// <summary>Reads Excel, CSV and TSV files row by row.</summary>
internal static class SheetReader
{
    // Older Excel files use Windows' own letters, which .NET only knows after this.
    static SheetReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static IExcelDataReader Open(string path)
    {
        var file = File.OpenRead(path);
        if (Path.GetExtension(path).ToLowerInvariant() is not (".csv" or ".tsv"))
            return ExcelReaderFactory.CreateReader(file);
        return ExcelReaderFactory.CreateCsvReader(file, new()
        {
            FallbackEncoding = Encoding.GetEncoding(1252),
            AutodetectSeparators = Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? ['\t'] : [',', ';', '\t', '|'],
        });
    }

    /// <summary>The names of the sheets that have something in them.</summary>
    public static IReadOnlyList<string> NamesOf(string path, CancellationToken cancel)
    {
        using var reader = Open(path);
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
