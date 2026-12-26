using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Markdig;

namespace WorksThere.Core;

/// <summary>Reads Markdown, web pages, ebooks and plain text.</summary>
internal static partial class TextReaders
{
    private const long LargestText = 50 * Destination.Megabyte;
    private const long LargestPicture = 50 * Destination.Megabyte;

    private const int DeepestIndent = 400;

    // Everything common except diagrams and formulas, which need scripts to show.
    private static readonly MarkdownPipeline Markdown = new MarkdownPipelineBuilder()
        .UseYamlFrontMatter().UsePipeTables().UseGridTables().UseEmphasisExtras().UseTaskLists().UseAutoLinks()
        .UseFootnotes().UseDefinitionLists().UseAutoIdentifiers().UseListExtras().Build();

    static TextReaders() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static TextDocument Read(string path, CancellationToken cancel)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".epub")
            return EpubReader.Read(path, cancel);
        if (new FileInfo(path).Length > LargestText)
            throw new DocumentException("This text is too large to convert.");
        var bytes = File.ReadAllBytes(path);
        cancel.ThrowIfCancellationRequested();

        string? title = null, author = null, language = null;
        IHtmlDocument page;
        if (extension is ".html" or ".htm")
        {
            page = Parse(new MemoryStream(bytes));
            title = page.Title;
            author = page.QuerySelector("meta[name=author i]")?.GetAttribute("content");
            language = page.DocumentElement.GetAttribute("lang");
        }
        else if (extension == ".txt")
        {
            page = Parse(string.Concat(Decode(bytes).ReplaceLineEndings("\n").Trim('\n').Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
                .Select(p => $"<p>{System.Net.WebUtility.HtmlEncode(p.Trim('\n')).Replace("\n", "<br>")}</p>\n")));
        }
        else
        {
            var text = Decode(bytes);
            if (Notes().Match(text) is { Success: true } notes)
            {
                string? Note(string name) => Regex.Match(notes.Value, $"^{name}:[ \t]*[\"']?(.+?)[\"']?[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } note
                    ? note.Groups[1].Value : null;
                (title, author, language) = (Note("title"), Note("author"), Note("lang(?:uage)?"));
            }
            // Lists inside lists take longer and longer to read.
            if (text.Split('\n').Count(l => l.Length > DeepestIndent && string.IsNullOrWhiteSpace(l[..DeepestIndent])) > DeepestIndent)
                throw new DocumentException("This file is too complicated to convert.");
            page = Parse(Markdig.Markdown.ToHtml(text, Markdown));
        }

        TextDocument.Clean(page.Body!, address => FindBeside(path, address));
        if (string.IsNullOrWhiteSpace(title))
            title = page.QuerySelector("h1")?.TextContent;
        if (string.IsNullOrWhiteSpace(title))
            title = Path.GetFileNameWithoutExtension(path);
        return new(page, OneLine(title)) { Author = string.IsNullOrWhiteSpace(author) ? null : OneLine(author), Language = ToLanguage(language) };
    }

    // Without anything that loads other files or runs scripts, this only reads.
    internal static IHtmlDocument Parse(string html) => new HtmlParser().ParseDocument(html);
    internal static IHtmlDocument Parse(Stream html) => new HtmlParser().ParseDocument(html);

    internal static string OneLine(string text) => Spaces().Replace(text, " ").Trim();

    internal static string? ToLanguage(string? text) => text is not null && LanguageCode().IsMatch(text.Trim()) ? text.Trim() : null;

    /// <summary>Leaves out what a Markdown file says about itself, except the title.</summary>
    internal static string WithoutNotes(string markdown) => Notes().Replace(markdown,
        notes => Regex.Match(notes.Value, @"^title:.*$", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } title
            ? $"---\n{title.Value.TrimEnd('\r')}\n---" : "", 1).TrimStart('\n', '\r');

    /// <summary>Reads text the way it was most likely saved.</summary>
    internal static string Decode(byte[] bytes)
    {
        using var marked = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        try
        {
            return marked.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes); // What older Windows programs use.
        }
    }

    /// <summary>
    /// Finds a picture in the folder of the text or in one inside it. A page from someone else could name any
    /// file on this PC or on a network, so nothing outside that folder is opened.
    /// </summary>
    private static byte[]? FindBeside(string path, string address)
    {
        try
        {
            var name = Uri.UnescapeDataString(address.Split('?', '#')[0]).Replace('/', Path.DirectorySeparatorChar);
            if (name.Contains(':') || name.StartsWith('\\') || name.StartsWith('/'))
                return null;
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var file = new FileInfo(Path.GetFullPath(Path.Combine(folder, name)));
            if (!file.FullName.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !file.Exists || file.LinkTarget is not null || file.Length > LargestPicture)
                return null;
            return File.ReadAllBytes(file.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The title and author some Markdown files start with.</summary>
    [GeneratedRegex(@"\A---[ \t]*\r?\n.*?^(---|\.\.\.)[ \t]*\r?$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Notes();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$")]
    private static partial Regex LanguageCode();
}
