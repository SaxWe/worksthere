using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AngleSharp.Dom;

namespace WorksThere.Core;

/// <summary>Copies a document without the names and dates hidden in it.</summary>
internal static partial class DocumentCleaner
{
    private const long LargestPart = 300 * Destination.Megabyte;
    private const long LargestFile = 4_000 * Destination.Megabyte;
    private static readonly DateTimeOffset NoDate = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero); // The earliest a zip can have.

    /// <summary>False for files that are only their text.</summary>
    public static bool CanHaveDetails(string path) => Path.GetExtension(path).ToLowerInvariant() is not (".csv" or ".tsv" or ".txt");

    /// <returns>What the person should know about the copy, or null.</returns>
    public static string? Clean(string path, string output, CancellationToken cancel)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".docx" or ".docm" or ".xlsx" or ".xlsm" or ".pptx" or ".pptm" or ".ppsx":
                return CleanOffice(path, output, cancel);
            case ".epub":
                CopyZip(path, output, (name, bytes) => name.EndsWith(".opf", StringComparison.OrdinalIgnoreCase) ? CleanBook(bytes) : bytes,
                    name => name.EndsWith(".opf", StringComparison.OrdinalIgnoreCase), cancel);
                return null;
            case ".html" or ".htm":
                CleanPage(path, output);
                return null;
            case ".md" or ".markdown":
                var text = TextReaders.Decode(File.ReadAllBytes(path));
                File.WriteAllText(output, TextReaders.WithoutNotes(text), new UTF8Encoding(false));
                return null;
            default:
                throw new ArgumentException("This kind has to become the newer one first.", nameof(path));
        }
    }

    private static string? CleanOffice(string path, string output, CancellationToken cancel)
    {
        var hasPhotos = false;
        CopyZip(path, output, (name, bytes) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (name.StartsWith("docProps/", StringComparison.OrdinalIgnoreCase) || name.StartsWith("docMetadata/", StringComparison.OrdinalIgnoreCase))
            {
                // An empty one of the same kind, because the rest of the file expects it.
                return Encoding.UTF8.GetBytes(FirstElement().Match(text) is { Success: true } first
                    ? $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<{first.Groups[1].Value}{first.Groups[2].Value.TrimEnd('/')}/>" : text);
            }
            text = Dates().Replace(text, "");
            text = WordNames().Replace(text, "$1=\"\"");
            text = SavedPlace().Replace(text, "");
            text = Template().Replace(text, "$1\"file:///Normal.dotm\"");
            if (PeopleFile().IsMatch(name))
                text = OtherNames().Replace(text, "$1=\"\"");
            if (name.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase))
                text = CommentNames().Replace(text, "$1$2");
            return Encoding.UTF8.GetBytes(text);
        }, name =>
        {
            var extension = Path.GetExtension(name).ToLowerInvariant();
            hasPhotos |= (extension is ".jpg" or ".jpeg" or ".tif" or ".tiff") && !name.StartsWith("docProps/");
            // Cells and slides can be huge and have no names in them.
            return extension is ".xml" or ".rels" && !name.StartsWith("xl/worksheets/sheet") && !name.StartsWith("xl/sharedStrings") && !name.StartsWith("customXml/");
        }, cancel);
        return hasPhotos ? "Photos inside it keep their own metadata." : null;
    }

    internal static void CopyZip(
        string path, string output, Func<string, byte[], byte[]> change, Func<string, bool> changes, CancellationToken cancel)
    {
        using var source = EpubReader.OpenZip(path);
        using var file = File.Create(output);
        using var copy = new ZipArchive(file, ZipArchiveMode.Create);
        // A small file can unpack into an endless one.
        var left = LargestFile;
        var buffer = new byte[81920];
        foreach (var entry in source.Entries)
        {
            var made = copy.CreateEntry(entry.FullName, entry.CompressedLength == entry.Length ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            made.LastWriteTime = NoDate;
            using var from = entry.Open();
            using var to = made.Open();
            if (changes(entry.FullName))
                to.Write(change(entry.FullName, EpubReader.ReadUpTo(from, LargestPart)));
            else
            {
                int count;
                while ((count = from.Read(buffer)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if ((left -= count) < 0)
                        throw new DocumentException("This file is too large to convert.");
                    to.Write(buffer, 0, count);
                }
            }
        }
    }

    /// <summary>Keeps the title and language, which readers need to show a book.</summary>
    private static byte[] CleanBook(byte[] bytes)
    {
        var book = EpubReader.ParseXml(bytes);
        var metadata = book.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
        var identifier = (string?)book.Root!.Attribute("unique-identifier");
        foreach (var note in metadata?.Elements().ToArray() ?? [])
        {
            var property = (string?)note.Attribute("property") ?? "";
            var name = (string?)note.Attribute("name") ?? "";
            var stays = note.Name.LocalName switch
            {
                "title" or "language" => true,
                "identifier" => (string?)note.Attribute("id") == identifier,
                "meta" => property.StartsWith("rendition:") || property == "dcterms:modified" || name == "cover",
                _ => false,
            };
            if (!stays)
                note.Remove();
            else if (note.Name.LocalName == "identifier")
                note.Value = $"urn:uuid:{Guid.NewGuid()}"; // Shops can put the buyer's number here.
            else if (property == "dcterms:modified")
                note.Value = "1980-01-01T00:00:00Z";
        }
        return Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + book.Root.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
    }

    private static void CleanPage(string path, string output)
    {
        using var page = TextReaders.Parse(new MemoryStream(File.ReadAllBytes(path)));
        foreach (var note in page.QuerySelectorAll("meta[name], meta[property], meta[itemprop]").ToArray())
        {
            if (note.GetAttribute("name")?.ToLowerInvariant() is not ("viewport" or "color-scheme" or "theme-color"))
                note.Remove();
        }
        foreach (var comment in page.Descendants<IComment>().ToArray())
            comment.Remove();
        // The text is saved as UTF-8, so the page must say so.
        foreach (var old in page.QuerySelectorAll("meta[charset], meta[http-equiv='content-type' i]").ToArray())
            old.Remove();
        var charset = page.CreateElement("meta");
        charset.SetAttribute("charset", "utf-8");
        page.Head!.Prepend(charset);
        File.WriteAllText(output, (page.Doctype is null ? "" : "<!DOCTYPE html>\n") + page.DocumentElement.OuterHtml, new UTF8Encoding(false));
    }

    [GeneratedRegex(@"<((?:\w+:)?(?:coreProperties|Properties|labelList))\b([^>]*)>")]
    private static partial Regex FirstElement();

    // Who made a tracked change or comment in Word, and when.
    [GeneratedRegex("""(\s(?:w:author|w:initials|w15:author|w15:userId))=(?:"[^"]*"|'[^']*')""")]
    private static partial Regex WordNames();

    [GeneratedRegex("""\s(?:w:date|w16du:dateUtc|w16cex:dateUtc)=(?:"[^"]*"|'[^']*')""")]
    private static partial Regex Dates();

    // Excel notes the folder a file was saved in, which often has the person's name.
    [GeneratedRegex(@"<(?:\w+:)?absPath\b[^>]*/>")]
    private static partial Regex SavedPlace();

    [GeneratedRegex("""(attachedTemplate"\s+Target=)"[^"]*""" + "\"")]
    private static partial Regex Template();

    [GeneratedRegex("""(\s(?:name|initials|userId|displayName))=(?:"[^"]*"|'[^']*')""")]
    private static partial Regex OtherNames();

    [GeneratedRegex("(<author>)[^<]*(</author>)")]
    private static partial Regex CommentNames();

    [GeneratedRegex(@"^(ppt/(commentAuthors|authors)|xl/persons/)", RegexOptions.IgnoreCase)]
    private static partial Regex PeopleFile();
}
