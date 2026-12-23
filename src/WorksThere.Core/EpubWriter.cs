using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Xhtml;

namespace WorksThere.Core;

/// <summary>Saves a text as an EPUB 3 ebook, with a chapter for each main heading.</summary>
internal static class EpubWriter
{
    private static readonly string[] Wrappers = ["div", "main", "article", "section"];

    private sealed record Chapter(string File, string Title, List<INode> Nodes);

    public static void Write(TextDocument text, string output)
    {
        var pictures = TakePictures(text);
        var chapters = Split(text);
        LinkChapters(chapters);

        using var file = File.Create(output);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        void Add(string name, string content, CompressionLevel level = CompressionLevel.Optimal)
        {
            using var stream = zip.CreateEntry(name, level).Open();
            stream.Write(new UTF8Encoding(false).GetBytes(content));
        }

        // Readers look for this as the first file, and it must not be compressed.
        Add("mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        Add("META-INF/container.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="book/book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>
            """);
        var title = Encode(text.Title);
        var language = text.Language ?? "und";
        Add("book/book.opf", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="id">urn:uuid:{Guid.NewGuid()}</dc:identifier>
            <dc:title>{title}</dc:title>
            <dc:language>{language}</dc:language>{(text.Author is { } author ? $"\n<dc:creator>{Encode(author)}</dc:creator>" : "")}
            <meta property="dcterms:modified">{(text.RemovesDate ? DateTime.UnixEpoch : DateTime.UtcNow):yyyy-MM-ddTHH:mm:ssZ}</meta>
            </metadata>
            <manifest>
            <item id="nav" href="contents.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="style" href="style.css" media-type="text/css"/>
            {string.Join("\n", chapters.Select((c, i) => $"<item id=\"chapter{i + 1}\" href=\"{c.File}\" media-type=\"application/xhtml+xml\"/>"))}
            {string.Join("\n", pictures.Select((p, i) => $"<item id=\"picture{i + 1}\" href=\"{p.Name}\" media-type=\"{PictureData.TypeOf(Path.GetExtension(p.Name))}\"/>"))}
            </manifest>
            <spine>
            {string.Join("\n", chapters.Select((_, i) => $"<itemref idref=\"chapter{i + 1}\"/>"))}
            </spine>
            </package>
            """);
        Add("book/style.css", """
            img { max-width: 100%; }
            pre { white-space: pre-wrap; }
            code { font-family: monospace; }
            blockquote { margin-left: 1em; }
            table { border-collapse: collapse; }
            td, th { padding: 0.2em 0.5em; border: 1px solid #999; }
            """);
        string Page(string name, string body) => $"""
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE html>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"{(text.Language is { } code ? $" lang=\"{code}\" xml:lang=\"{code}\"" : "")}>
            <head><title>{Encode(name)}</title><link rel="stylesheet" type="text/css" href="style.css"/></head>
            <body>
            {body}
            </body>
            </html>
            """;
        Add("book/contents.xhtml", Page(text.Title,
            $"<nav epub:type=\"toc\"><h1>{title}</h1><ol>{string.Concat(chapters.Select(c => $"<li><a href=\"{c.File}\">{Encode(c.Title)}</a></li>"))}</ol></nav>"));
        foreach (var chapter in chapters)
            Add("book/" + chapter.File, Page(chapter.Title, Clean(string.Concat(chapter.Nodes.Select(n => n.ToHtml(XhtmlMarkupFormatter.Instance))))));
        foreach (var (name, bytes) in pictures)
        {
            using var stream = zip.CreateEntry("book/" + name, CompressionLevel.NoCompression).Open();
            stream.Write(bytes);
        }
    }

    private static List<(string Name, byte[] Bytes)> TakePictures(TextDocument text)
    {
        List<(string, byte[])> pictures = [];
        Dictionary<string, string> saved = [];
        foreach (var image in text.Body.QuerySelectorAll("img"))
        {
            var source = image.GetAttribute("src")!;
            if (PictureData.Parse(source) is not { } bytes)
            {
                // Ebooks can't show pictures from the internet, so this one becomes a link.
                var link = text.Page.CreateElement("a");
                link.SetAttribute("href", source);
                link.TextContent = image.GetAttribute("alt") is { Length: > 0 } alt ? alt : source;
                if (image.Closest("a") is null)
                    image.Replace(link);
                else
                    image.Replace(text.Page.CreateTextNode(link.TextContent));
                continue;
            }
            if (!saved.TryGetValue(source, out var name))
            {
                name = saved[source] = $"picture{pictures.Count + 1}{PictureData.ExtensionOf(bytes)}";
                pictures.Add((name, bytes));
            }
            image.SetAttribute("src", name);
            if (!image.HasAttribute("alt"))
                image.SetAttribute("alt", "");
        }
        return pictures;
    }

    private static List<Chapter> Split(TextDocument text)
    {
        // Pages often have everything inside one or more boxes.
        INode root = text.Body;
        while (root.ChildNodes.Where(n => n is IElement || !string.IsNullOrWhiteSpace(n.TextContent)).ToArray() is [IElement only] && Wrappers.Contains(only.LocalName))
            root = only;
        var nodes = root.ChildNodes.ToArray();
        int Count(string heading) => nodes.OfType<IElement>().Count(e => e.LocalName == heading);
        var level = Count("h1") > 1 ? "h1" : Count("h2") > 1 ? "h2" : null;

        List<Chapter> chapters = [];
        List<INode> current = [];
        var title = text.Title;
        void Finish()
        {
            if (current.Any(n => n is IElement || !string.IsNullOrWhiteSpace(n.TextContent)))
                chapters.Add(new($"chapter{chapters.Count + 1}.xhtml", title, current));
            current = [];
        }
        foreach (var node in nodes)
        {
            if (level is not null && node is IElement element && element.LocalName == level)
            {
                Finish();
                title = TextReaders.OneLine(element.TextContent) is { Length: > 0 } heading ? heading : text.Title;
            }
            current.Add(node);
        }
        Finish();
        return chapters.Count > 0 ? chapters : throw new DocumentException("There is no text in this file.");
    }

    /// <summary>Points links to the chapter their target is in now.</summary>
    private static void LinkChapters(List<Chapter> chapters)
    {
        static IEnumerable<IElement> Elements(Chapter chapter) =>
            chapter.Nodes.OfType<IElement>().SelectMany(e => e.QuerySelectorAll("*").Prepend(e));

        Dictionary<string, string> places = [];
        foreach (var chapter in chapters)
        {
            foreach (var element in Elements(chapter).Where(e => e.HasAttribute("id")))
            {
                var id = XmlConvert.EncodeLocalName(element.Id!.Replace(' ', '-'))!;
                // The same name twice isn't allowed, and links go to the first one anyway.
                if (id.Length > 0 && places.TryAdd(element.Id, $"{chapter.File}#{id}"))
                    element.Id = id;
                else
                    element.RemoveAttribute("id");
            }
        }
        foreach (var link in chapters.SelectMany(Elements).Where(e => e.HasAttribute("href")).ToArray())
        {
            var address = link.GetAttribute("href")!;
            if (address.StartsWith('#') && (places.TryGetValue(address[1..], out var place) || places.TryGetValue(Uri.UnescapeDataString(address[1..]), out place)))
                link.SetAttribute("href", place);
            else if (!Uri.TryCreate(address, UriKind.Absolute, out _))
                link.RemoveAttribute("href"); // Another file on this PC, which isn't in the book.
        }
    }

    private static string Encode(string text) => Clean(WebUtility.HtmlEncode(text));

    // Some control characters can't be in an ebook at all.
    private static string Clean(string text) => string.Concat(text.EnumerateRunes().Where(r => r.Value > 0xFFFF || XmlConvert.IsXmlChar((char)r.Value)));
}
