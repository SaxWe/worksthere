using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Dom;

namespace WorksThere.Core;

/// <summary>Reads an ebook as one long page.</summary>
internal static class EpubReader
{
    // A small file can unpack into an endless one. No real book is this large.
    private const long LargestPart = 50 * Destination.Megabyte;
    private const long LargestBook = 500 * Destination.Megabyte;

    public static TextDocument Read(string path, CancellationToken cancel)
    {
        using var zip = OpenZip(path);
        long left = LargestBook;
        byte[]? Load(string name)
        {
            cancel.ThrowIfCancellationRequested();
            if (zip.GetEntry(name) is not { } entry)
                return null;
            using var stream = entry.Open();
            var bytes = ReadUpTo(stream, Math.Min(LargestPart, left));
            left -= bytes.Length;
            return bytes;
        }

        // Fonts are often scrambled, which doesn't matter here. Anything else means the shop locked the book.
        if (Load("META-INF/encryption.xml") is { } locks && ParseXml(locks).Descendants().Where(e => e.Name.LocalName == "CipherReference")
            .Any(e => Path.GetExtension((string?)e.Attribute("URI") ?? "").ToLowerInvariant() is not (".ttf" or ".otf" or ".woff" or ".woff2")))
            throw new DocumentException("This ebook is locked by the shop it came from, so it can't be converted.");

        var package = Load("META-INF/container.xml") is { } container
            ? (string?)ParseXml(container).Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path") : null;
        if (package is null || Load(package) is not { } packageBytes)
            throw new DocumentException("This isn't an ebook WorksThere can open.");
        var book = ParseXml(packageBytes);
        string? Note(string name) => book.Descendants().FirstOrDefault(e => e.Name.LocalName == name && e.Name.NamespaceName.Contains("purl.org/dc"))?.Value is { } value
            && !string.IsNullOrWhiteSpace(value) ? TextReaders.OneLine(value) : null;

        var files = book.Descendants().Where(e => e.Name.LocalName == "item" && e.Attribute("id") is not null && e.Attribute("href") is not null)
            .DistinctBy(e => e.Attribute("id")!.Value)
            .ToDictionary(e => e.Attribute("id")!.Value, e => Resolve(package, e.Attribute("href")!.Value).Path);
        var chapters = book.Descendants().Where(e => e.Name.LocalName == "itemref")
            .Select(e => files.GetValueOrDefault((string?)e.Attribute("idref") ?? "")).OfType<string>().Distinct().ToList();

        var page = TextReaders.Parse("<body></body>");
        for (var i = 0; i < chapters.Count; i++)
        {
            if (Load(chapters[i]) is not { } bytes)
                continue;
            using var chapter = TextReaders.Parse(new MemoryStream(FixEmptyElements(bytes)));
            var body = chapter.Body!;
            TextDocument.Clean(body, address => Load(Resolve(chapters[i], address).Path));

            // All chapters share one page now, so their names for places in them get the chapter's number.
            foreach (var element in body.QuerySelectorAll("[id]"))
                element.Id = $"c{i + 1}-{element.Id}";
            foreach (var link in body.QuerySelectorAll("a[href]"))
            {
                var address = link.GetAttribute("href")!;
                if (Uri.TryCreate(address, UriKind.Absolute, out _))
                    continue;
                var (target, place) = Resolve(chapters[i], address);
                var number = target.Length == 0 ? i : chapters.IndexOf(target);
                if (number < 0)
                    link.RemoveAttribute("href");
                else
                    link.SetAttribute("href", $"#c{number + 1}" + (place is null ? "" : "-" + place));
            }

            var section = page.CreateElement("section");
            section.Id = $"c{i + 1}";
            foreach (var node in body.ChildNodes.ToArray())
                section.AppendChild(page.Import(node));
            page.Body!.AppendChild(section);
        }
        if (page.Body!.ChildElementCount == 0)
            throw new DocumentException("There is no text in this ebook.");
        return new(page, Note("title") ?? Path.GetFileNameWithoutExtension(path)) { Author = Note("creator"), Language = TextReaders.ToLanguage(Note("language")) };
    }

    internal static ZipArchive OpenZip(string path)
    {
        try
        {
            return ZipFile.OpenRead(path);
        }
        catch (InvalidDataException)
        {
            throw new DocumentException("This file is damaged, or its name has the wrong ending.");
        }
    }

    internal static byte[] ReadUpTo(Stream stream, long most)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (memory.Length + count > most)
                throw new DocumentException("This file is too large to convert.");
            memory.Write(buffer, 0, count);
        }
        return memory.ToArray();
    }

    /// <summary>Never loads anything a file points to.</summary>
    internal static XDocument ParseXml(byte[] bytes)
    {
        using var reader = XmlReader.Create(new MemoryStream(bytes), new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    /// <summary>In ebooks &lt;a/&gt; is a whole element, but a web page would take the rest of the text as part of it.</summary>
    private static byte[] FixEmptyElements(byte[] bytes)
    {
        try
        {
            var page = ParseXml(bytes);
            foreach (var empty in page.Descendants().Where(e => e.IsEmpty && e.Name.LocalName is not
                ("br" or "hr" or "img" or "image" or "input" or "col" or "wbr" or "link" or "meta" or "base")).ToArray())
                empty.Value = "";
            return Encoding.UTF8.GetBytes("<!DOCTYPE html>" + page.Root!.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        }
        catch (XmlException)
        {
            return bytes; // Not quite right as XML, but readable as a web page.
        }
    }

    /// <summary>The place in the zip that an address in <paramref name="from"/> means. The path is empty for a place in the same file.</summary>
    private static (string Path, string? Place) Resolve(string from, string address)
    {
        var parts = address.Split('#', 2);
        var place = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        if (parts[0].Length == 0)
            return ("", place);
        var path = new List<string>(from.Split('/')[..^1]);
        foreach (var part in Uri.UnescapeDataString(parts[0]).Split('/'))
        {
            if (part == "..")
                path.RemoveRange(Math.Max(0, path.Count - 1), Math.Min(1, path.Count));
            else if (part is not ("." or ""))
                path.Add(part);
        }
        return (string.Join('/', path), place);
    }
}
