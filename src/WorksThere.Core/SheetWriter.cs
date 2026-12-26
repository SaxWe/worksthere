using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace WorksThere.Core;

/// <summary>Writes spreadsheets as CSV or as a plain Excel file.</summary>
internal static partial class SheetWriter
{
    private const int MostRows = 1_048_576; // Excel's own limits.
    private const int MostColumns = 16_384;
    private const int LongestText = 32_767;
    private const int RowsToMeasure = 100;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>Saves each sheet that has something in it.</summary>
    /// <returns>What the person should know, or null.</returns>
    public static string? ToCsvs(string path, string folder, CancellationToken cancel)
    {
        string? note = null;
        var names = SheetReader.NamesOf(path, cancel);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
        {
            var name = string.Concat(names[i].Select(c => c < ' ' || "\"<>|:*?\\/".Contains(c) ? '_' : c)).Trim(' ', '.');
            // Windows keeps some names, such as CON, for itself.
            if (name.Length == 0 || ReservedName().IsMatch(name))
                name = $"Sheet {name}".Trim();
            note = ToCsv(path, i, Path.Combine(folder, Unique(name, 200, used) + ".csv"), cancel) ?? note;
        }
        return note;
    }

    /// <param name="index">Which of the sheets that have something in them.</param>
    /// <returns>What the person should know, or null.</returns>
    public static string? ToCsv(string path, int index, string output, CancellationToken cancel)
    {
        using var reader = SheetReader.Open(path, cancel);
        // Excel needs the mark at the start to show accents properly.
        using var writer = new StreamWriter(output, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { NewLine = "\r\n" };
        var marked = false;
        string Text(object? cell)
        {
            if (cell is not string text || !StartsFormula(text))
                return TextOf(cell);
            marked = true;
            return "'" + text;
        }
        do
        {
            var found = false;
            foreach (var row in SheetReader.Rows(reader, cancel))
            {
                found = true;
                if (index > 0)
                    break;
                writer.WriteLine(string.Join(',', row.Select(c => Quote(Text(c)))));
            }
            if (found && index-- == 0)
                break;
        }
        while (reader.NextResult());
        return marked ? "Text that a spreadsheet app would run as a formula has a ' in front." : null;
    }

    /// <summary>
    /// True for text that Excel would run as a formula when it opens a CSV, which can send what's in other cells to
    /// a website. Numbers and phone numbers such as +1 555 0100 are fine.
    /// </summary>
    internal static bool StartsFormula(string text) =>
        text.TrimStart() is [('=' or '@' or '+' or '-'), ..] start && !HarmlessSign().IsMatch(start);

    private static string Quote(string text) =>
        text.AsSpan().IndexOfAny(",\"\r\n") >= 0 || text != text.Trim() ? $"\"{text.Replace("\"", "\"\"")}\"" : text;

    internal static string TextOf(object? cell) => cell switch
    {
        null => "",
        bool yes => yes ? "TRUE" : "FALSE",
        // Excel counts days from the end of 1899, so a time alone has that date.
        DateTime { Year: < 1900 } time => time.ToString("HH:mm:ss", Plain),
        DateTime { TimeOfDay.Ticks: 0 } day => day.ToString("yyyy-MM-dd", Plain),
        DateTime moment => moment.ToString("yyyy-MM-dd HH:mm:ss", Plain),
        TimeSpan time => $"{(long)time.TotalHours:00}:{time:mm\\:ss}",
        IFormattable number => number.ToString(null, Plain),
        _ => cell.ToString() ?? "",
    };

    public static void ToExcel(string path, string output, CancellationToken cancel)
    {
        using var reader = SheetReader.Open(path, cancel);
        var isText = Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".tsv";
        using var file = File.Create(output);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        List<string> names = [];
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        do
        {
            var name = string.Concat((isText ? Path.GetFileNameWithoutExtension(path) : reader.Name ?? "")
                .Select(c => c < ' ' || "[]:*?/\\".Contains(c) ? '_' : c)).Trim(' ', '\'');
            names.Add(Unique(name.Length == 0 ? "Sheet" : name, 31, used));
            WriteSheet(zip, names.Count, SheetReader.Rows(reader, cancel).Select(r => isText ? Array.ConvertAll(r, Understand) : r));
        }
        while (reader.NextResult());

        Write(zip, "xl/workbook.xml", xml =>
        {
            xml.WriteStartElement("workbook", Main);
            xml.WriteAttributeString("xmlns", "r", null, Links);
            xml.WriteStartElement("sheets");
            for (var i = 1; i <= names.Count; i++)
            {
                xml.WriteStartElement("sheet");
                xml.WriteAttributeString("name", Clean(names[i - 1]));
                xml.WriteAttributeString("sheetId", i.ToString(Plain));
                xml.WriteAttributeString("id", Links, $"rId{i}");
                xml.WriteEndElement();
            }
        });
        const string relations = "http://schemas.openxmlformats.org/package/2006/relationships";
        void Relate(string entry, IEnumerable<(string Type, string Target)> targets) => Write(zip, entry, xml =>
        {
            xml.WriteStartElement("Relationships", relations);
            var id = 1;
            foreach (var (type, target) in targets)
            {
                xml.WriteStartElement("Relationship");
                xml.WriteAttributeString("Id", $"rId{id++}");
                xml.WriteAttributeString("Type", $"{Links}/{type}");
                xml.WriteAttributeString("Target", target);
                xml.WriteEndElement();
            }
        });
        Relate("_rels/.rels", [("officeDocument", "xl/workbook.xml")]);
        Relate("xl/_rels/workbook.xml.rels", [.. names.Select((_, i) => ("worksheet", $"worksheets/sheet{i + 1}.xml")), ("styles", "styles.xml")]);
        WriteText(zip, "xl/styles.xml", $"""
            <styleSheet xmlns="{Main}"><numFmts count="1"><numFmt numFmtId="164" formatCode="[h]:mm:ss"/></numFmts><fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="4"><xf/><xf numFmtId="14" applyNumberFormat="1"/><xf numFmtId="22" applyNumberFormat="1"/><xf numFmtId="164" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
            """);
        const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml";
        WriteText(zip, "[Content_Types].xml",
            """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>"""
            + $"""<Override PartName="/xl/workbook.xml" ContentType="{type}.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{type}.styles+xml"/>"""
            + string.Concat(names.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="{type}.worksheet+xml"/>"""))
            + "</Types>");
    }

    private static void WriteSheet(ZipArchive zip, int number, IEnumerable<object?[]> source) => Write(zip, $"xl/worksheets/sheet{number}.xml", xml =>
    {
        using var rows = source.GetEnumerator();
        // The first rows say how wide the columns should be.
        List<object?[]> first = [];
        while (first.Count < RowsToMeasure && rows.MoveNext())
            first.Add(rows.Current);

        xml.WriteStartElement("worksheet", Main);
        var columns = first.Count == 0 ? 0 : first.Max(r => r.Length);
        if (columns is > 0 and <= MostColumns)
        {
            xml.WriteStartElement("cols");
            for (var i = 0; i < columns; i++)
            {
                var longest = first.Max(r => i < r.Length ? TextOf(r[i]).Length : 0);
                xml.WriteStartElement("col");
                xml.WriteAttributeString("min", (i + 1).ToString(Plain));
                xml.WriteAttributeString("max", (i + 1).ToString(Plain));
                xml.WriteAttributeString("width", Math.Clamp(longest + 2, 9, 60).ToString(Plain));
                xml.WriteAttributeString("customWidth", "1");
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }

        xml.WriteStartElement("sheetData");
        var row = 0;
        foreach (var cells in first)
            WriteRow(xml, ++row, cells);
        while (rows.MoveNext())
            WriteRow(xml, ++row, rows.Current);
    });

    private static void WriteRow(XmlWriter xml, int number, object?[] cells)
    {
        if (number > MostRows || cells.Length > MostColumns)
            throw new DocumentException("This has more rows or columns than an Excel file can hold.");
        xml.WriteStartElement("row");
        xml.WriteAttributeString("r", number.ToString(Plain));
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            if (cell is null or "")
                continue;
            xml.WriteStartElement("c");
            xml.WriteAttributeString("r", ColumnName(i) + number.ToString(Plain));
            switch (cell)
            {
                case bool yes:
                    xml.WriteAttributeString("t", "b");
                    xml.WriteElementString("v", yes ? "1" : "0");
                    break;
                case DateTime time when time.Year >= 1900 || TextOf(time).Length == 8:
                    xml.WriteAttributeString("s", time.Year < 1900 ? "3" : time.TimeOfDay == default ? "1" : "2");
                    xml.WriteElementString("v", (time.Year < 1900 ? time.TimeOfDay.TotalDays : time.ToOADate()).ToString("R", Plain));
                    break;
                case TimeSpan time:
                    xml.WriteAttributeString("s", "3");
                    xml.WriteElementString("v", time.TotalDays.ToString("R", Plain));
                    break;
                case double or int or long or decimal or float:
                    xml.WriteElementString("v", ((IFormattable)cell).ToString(null, Plain));
                    break;
                default:
                    var text = Clean(TextOf(cell));
                    if (text.Length > LongestText)
                        throw new DocumentException("One cell has more text than an Excel file can hold.");
                    xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteStartElement("is");
                    xml.WriteStartElement("t");
                    if (text != text.Trim())
                        xml.WriteAttributeString("xml", "space", null, "preserve");
                    xml.WriteString(text);
                    xml.WriteEndElement();
                    xml.WriteEndElement();
                    break;
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    /// <summary>
    /// Turns the text of a CSV cell into a number or date, but only when it still means the same. Phone
    /// numbers, postal codes with a zero in front and long card numbers stay exactly as they are.
    /// </summary>
    internal static object? Understand(object? cell)
    {
        if (cell is not string text)
            return cell;
        if (Number().IsMatch(text) && text.Count(char.IsAsciiDigit) <= 15)
            return double.Parse(text, Plain);
        if (Day().IsMatch(text) && DateTime.TryParseExact(text, "yyyy-MM-dd", Plain, DateTimeStyles.None, out var day) && day.Year > 1900)
            return day;
        return text switch { "TRUE" => true, "FALSE" => false, _ => text };
    }

    /// <summary>A, B, up to Z, then AA.</summary>
    internal static string ColumnName(int index) => index < 26 ? $"{(char)('A' + index)}" : ColumnName(index / 26 - 1) + (char)('A' + index % 26);

    private static string Unique(string name, int longest, HashSet<string> used)
    {
        var unique = name[..Math.Min(name.Length, longest)];
        for (var number = 2; !used.Add(unique); number++)
        {
            var ending = $" ({number})";
            unique = name[..Math.Min(name.Length, longest - ending.Length)] + ending;
        }
        return unique;
    }

    // Some control characters can't be in these files at all.
    private static string Clean(string text) => text.All(XmlConvert.IsXmlChar) ? text
        : string.Concat(text.EnumerateRunes().Where(r => r.Value > 0xFFFF || XmlConvert.IsXmlChar((char)r.Value)));

    private static void Write(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(name).Open();
        using var xml = XmlWriter.Create(stream, new() { Encoding = new UTF8Encoding(false) });
        xml.WriteStartDocument(standalone: true);
        write(xml);
        xml.WriteEndDocument();
    }

    private static void WriteText(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n" + xml.Trim());
    }

    [GeneratedRegex(@"^-?(0|[1-9]\d*)(\.\d+)?$")]
    private static partial Regex Number();

    [GeneratedRegex(@"^[+-][\d\s().,/-]*%?$|^[@=]$")]
    private static partial Regex HarmlessSign();

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d$")]
    private static partial Regex Day();

    [GeneratedRegex(@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();
}
