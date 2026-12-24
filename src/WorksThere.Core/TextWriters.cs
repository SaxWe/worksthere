using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using ReverseMarkdown;

namespace WorksThere.Core;

/// <summary>Saves a text as a web page, Markdown or plain text.</summary>
internal static partial class TextWriters
{
    internal const string Style = """
        body { max-width: 42em; margin: 2em auto; padding: 0 1em; font-family: system-ui, sans-serif; line-height: 1.6; }
        img { max-width: 100%; height: auto; }
        pre { overflow-x: auto; padding: 1em; background: #f4f4f4; }
        code { font-family: Consolas, monospace; }
        blockquote { margin-left: 0; padding-left: 1em; border-left: 3px solid #ccc; }
        table { border-collapse: collapse; }
        td, th { padding: 0.3em 0.7em; border: 1px solid #ccc; }
        """;

    private static readonly HashSet<string> Blocks =
    [
        "address", "article", "aside", "blockquote", "center", "dd", "details", "div", "dl", "dt", "figcaption", "figure", "footer", "h1", "h2",
        "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section", "summary", "table", "tr", "ul",
    ];

    public static void ToHtml(TextDocument text, string output)
    {
        var author = text.Author is { } name ? $"\n<meta name=\"author\" content=\"{WebUtility.HtmlEncode(name)}\">" : "";
        var language = text.Language is { } code ? $" lang=\"{code}\"" : "";
        File.WriteAllText(output, $"""
            <!DOCTYPE html>
            <html{language}>
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{WebUtility.HtmlEncode(text.Title)}</title>{author}
            <style>
            {Style}
            </style>
            </head>
            <body>
            {text.Body.InnerHtml.Trim()}
            </body>
            </html>

            """.ReplaceLineEndings("\n"), new UTF8Encoding(false));
    }

    /// <param name="pictures">A folder beside the text for its pictures, or null when it has none.</param>
    public static void ToMarkdown(TextDocument text, string output, string? pictures)
    {
        if (pictures is not null)
        {
            Directory.CreateDirectory(pictures);
            var number = 0;
            Dictionary<string, string> saved = []; // A book can show the same picture many times.
            foreach (var image in text.Body.QuerySelectorAll("img[src^='data:']"))
            {
                var source = image.GetAttribute("src")!;
                if (!saved.TryGetValue(source, out var name))
                {
                    var bytes = PictureData.Parse(source)!;
                    name = saved[source] = $"picture {++number:00}{PictureData.ExtensionOf(bytes)}";
                    File.WriteAllBytes(Path.Combine(pictures, name), bytes);
                }
                image.SetAttribute("src", $"{Path.GetFileName(pictures)}/{Uri.EscapeDataString(name)}");
            }
        }
        var converter = new Converter(new Config
        {
            GithubFlavored = true,
            Tags = { Unknown = Config.UnknownTagsOption.Bypass },
            Formatting = { RemoveComments = true },
            Links = { SmartHref = true },
        });
        File.WriteAllText(output, converter.Convert(text.Body.InnerHtml).ReplaceLineEndings("\n").Trim() + "\n", new UTF8Encoding(false));
    }

    public static void ToPlainText(TextDocument text, string output)
    {
        var plain = new StringBuilder();
        Append(plain, text.Body, isExact: false);
        var tidy = ManyLines().Replace(EndSpaces().Replace(plain.ToString(), "\n"), "\n\n").Trim();
        // Notepad on older Windows versions needs these line endings, and the mark at the start for accents.
        File.WriteAllText(output, tidy.ReplaceLineEndings("\r\n") + "\r\n", new UTF8Encoding(true));
    }

    private static void Append(StringBuilder plain, INode node, bool isExact)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is IText words)
            {
                var text = isExact ? words.Data : Spaces().Replace(words.Data, " ");
                plain.Append(!isExact && (plain.Length == 0 || plain[^1] is '\n' or ' ' or '\t') ? text.TrimStart(' ') : text);
                continue;
            }
            if (child is not IElement element)
                continue;
            var name = element.LocalName;
            if (name == "br")
            {
                plain.Append('\n');
                continue;
            }
            if (name == "img")
            {
                if (element.GetAttribute("alt") is { Length: > 0 } alt)
                    plain.Append($"[{alt}]");
                continue;
            }
            var isBlock = Blocks.Contains(name);
            if (isBlock)
                StartLine(plain);
            if (name == "li")
                plain.Append(element.ParentElement is { LocalName: "ol" } list ? $"{Array.IndexOf([.. list.Children], element) + 1}. " : "- ");
            else if (name == "input")
                plain.Append(element.HasAttribute("checked") ? "[x] " : "[ ] ");
            else if (name is "td" or "th" && element.PreviousElementSibling is not null)
            {
                while (plain.Length > 0 && plain[^1] == ' ')
                    plain.Length--;
                plain.Append('\t');
            }
            Append(plain, element, isExact || name == "pre");
            if (!isBlock)
                continue;
            StartLine(plain);
            // List items and table rows stay together. Everything else gets a line in between.
            if (name is not ("li" or "tr" or "dt") && element.Closest("li") is null)
                plain.Append('\n');
        }
    }

    private static void StartLine(StringBuilder plain)
    {
        while (plain.Length > 0 && plain[^1] == ' ')
            plain.Length--;
        if (plain.Length > 0 && plain[^1] != '\n')
            plain.Append('\n');
    }

    [GeneratedRegex("[ \t\r\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex("[ \t]+\n")]
    private static partial Regex EndSpaces();

    [GeneratedRegex("\n{3,}")]
    private static partial Regex ManyLines();
}
