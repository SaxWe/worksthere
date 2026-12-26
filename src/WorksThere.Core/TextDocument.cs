using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace WorksThere.Core;

/// <summary>A text or ebook in memory. It's a clean web page: no scripts, no styles, and pictures inside it.</summary>
internal sealed class TextDocument(IHtmlDocument page, string title) : IDisposable
{
    private const int DeepestNesting = 200;

    /// <summary>Everything that is kept. Other elements disappear, but what's in them stays.</summary>
    private static readonly HashSet<string> Elements =
    [
        "a", "abbr", "article", "aside", "b", "blockquote", "br", "caption", "center", "cite", "code", "col", "colgroup", "dd", "del",
        "details", "dfn", "div", "dl", "dt", "em", "figcaption", "figure", "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr",
        "i", "img", "input", "ins", "kbd", "li", "main", "mark", "nav", "ol", "p", "pre", "q", "rp", "rt", "ruby", "s", "samp", "section",
        "small", "span", "strike", "strong", "sub", "summary", "sup", "table", "tbody", "td", "tfoot", "th", "thead", "time", "tr", "tt",
        "u", "ul", "var", "wbr",
    ];

    /// <summary>These go together with what's in them.</summary>
    private static readonly HashSet<string> Dropped =
    [
        "script", "style", "link", "meta", "base", "title", "head", "template", "noscript", "iframe", "frame", "object", "embed", "applet",
        "audio", "video", "canvas", "svg", "math", "select", "button", "textarea", "dialog",
    ];

    private static readonly HashSet<string> Attributes =
        ["id", "href", "src", "alt", "title", "colspan", "rowspan", "lang", "dir", "start", "align", "type", "checked", "disabled"];

    public IHtmlDocument Page { get; } = page;
    public IElement Body => Page.Body!;
    public string Title { get; } = title;
    public string? Author { get; set; }
    /// <summary>True when the new file must not say when it was made.</summary>
    public bool RemovesDate { get; set; }

    public string? Language { get; init; }
    public bool HasPictures => Body.QuerySelector("img[src^='data:']") is not null;

    public void Dispose() => Page.Dispose();

    /// <summary>
    /// Removes everything that could run, load something or change how the page works.
    /// </summary>
    /// <param name="findPicture">Returns a picture from beside the text, or null. Gets the address as it's written.</param>
    public static void Clean(IElement body, Func<string, byte[]?> findPicture)
    {
        // Going up from the end means an element's children are done before it is.
        var elements = body.QuerySelectorAll("*").ToArray();
        // The libraries go through the page level by level inside each other, so endless levels would crash the app.
        foreach (var element in elements)
        {
            var depth = 0;
            for (var parent = element.ParentElement; parent is not null && parent != body; parent = parent.ParentElement)
            {
                if (++depth > DeepestNesting)
                    throw new DocumentException("This file is too complicated to convert.");
            }
        }

        foreach (var element in elements.Reverse())
        {
            var name = element.LocalName.ToLowerInvariant();
            if (name == "svg" && element.QuerySelector("image") is { } drawn)
            {
                // Ebook covers are often a picture inside a drawing.
                var image = body.Owner!.CreateElement("img");
                image.SetAttribute("src", Picture(drawn.Attributes.FirstOrDefault(a => a.LocalName == "href")?.Value, findPicture) ?? "");
                image.SetAttribute("alt", "");
                element.Replace(image);
                continue;
            }
            if (name == "image" && element.Closest("svg") is not null)
                continue; // Handled together with its drawing.
            if (Dropped.Contains(name) || (name == "input" && element.GetAttribute("type")?.ToLowerInvariant() != "checkbox"))
            {
                element.Remove();
                continue;
            }
            if (!Elements.Contains(name))
            {
                element.Replace([.. element.ChildNodes]);
                continue;
            }

            foreach (var attribute in element.Attributes.ToArray())
            {
                // The class of code says which language it is.
                var stays = Attributes.Contains(attribute.Name)
                    || (attribute.Name == "class" && name == "code" && attribute.Value.StartsWith("language-", StringComparison.Ordinal));
                if (!stays || attribute.NamespaceUri is not null)
                    element.RemoveAttribute(attribute.NamespaceUri, attribute.LocalName);
            }
            if (element.GetAttribute("href") is { } link && !IsSafe(link))
                element.RemoveAttribute("href");
            if (name != "img")
                element.RemoveAttribute("src");
            else if (element.GetAttribute("src")?.Trim() is { } online && IsOnline(online))
            {
                // Showing it would tell that website when the new file is opened, so it becomes a link.
                var text = element.GetAttribute("alt") is { Length: > 0 } words ? words : online;
                if (element.Closest("a") is not null)
                {
                    element.Replace(body.Owner!.CreateTextNode(text));
                    continue;
                }
                var toPicture = body.Owner!.CreateElement("a");
                toPicture.SetAttribute("href", online);
                toPicture.TextContent = text;
                element.Replace(toPicture);
            }
            else if (Picture(element.GetAttribute("src"), findPicture) is { } picture)
                element.SetAttribute("src", picture);
            else if (element.GetAttribute("alt") is { Length: > 0 } alt)
                element.Replace(body.Owner!.CreateTextNode($"[{alt}]"));
            else
                element.Remove();
        }
        foreach (var comment in body.Descendants<IComment>().ToArray())
            comment.Remove();
    }

    private static bool IsSafe(string link) =>
        !Uri.TryCreate(string.Concat(link.Where(c => c > ' ')), UriKind.Absolute, out var address)
        || address.Scheme is "http" or "https" or "mailto" or "tel";

    private static bool IsOnline(string source) =>
        source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture as part of the page.</summary>
    private static string? Picture(string? source, Func<string, byte[]?> find)
    {
        source = source?.Trim();
        if (string.IsNullOrEmpty(source))
            return null;
        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return PictureData.Parse(source) is { } inside ? PictureData.ToText(inside) : null;
        return find(source) is { } bytes ? PictureData.ToText(bytes) : null;
    }
}

/// <summary>Pictures written as text inside a page.</summary>
internal static class PictureData
{
    /// <summary>The ending for a picture, going by its first bytes, or null for something else.</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg"
        : bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? ".png"
        : bytes.StartsWith("GIF8"u8) ? ".gif"
        : bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? ".webp"
        : null;

    public static string TypeOf(string extension) => extension == ".jpg" ? "image/jpeg" : "image/" + extension[1..];

    public static string? ToText(byte[] bytes) =>
        ExtensionOf(bytes) is { } extension ? $"data:{TypeOf(extension)};base64,{Convert.ToBase64String(bytes)}" : null;

    public static byte[]? Parse(string source)
    {
        var comma = source.IndexOf(',');
        if (comma < 0 || !source[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            return Convert.FromBase64String(Uri.UnescapeDataString(source[(comma + 1)..]));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
