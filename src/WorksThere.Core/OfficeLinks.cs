using System.Text;
using System.Text.RegularExpressions;

namespace WorksThere.Core;

/// <summary>
/// Documents can show pictures and use templates from the internet or another PC. Office gets them when it opens the
/// document, which tells whoever made it when and where that was. This takes them out of the copy that's converted.
/// </summary>
internal static partial class OfficeLinks
{
    // An address on this PC that doesn't exist, so the place of a picture stays empty. Links to click are left alone.
    private const string Nowhere = "file:///C:/left-out";
    private const long LargestOldFile = 1_000 * Destination.Megabyte;

    /// <summary>Changes the file itself, so it must be a copy.</summary>
    public static void Remove(string copy, CancellationToken cancel)
    {
        var isOpenDocument = Path.GetExtension(copy) is ".odt" or ".odp";
        if (!isOpenDocument && Path.GetExtension(copy) is not (".docx" or ".docm" or ".pptx" or ".pptm" or ".ppsx" or ".xlsb"))
            return;
        var changed = copy + ".offline";
        DocumentCleaner.CopyZip(copy, changed, (name, bytes) =>
        {
            var text = Encoding.UTF8.GetString(bytes);
            var without = isOpenDocument ? InOpenDocument().Replace(text, $"$1\"{Nowhere}\"")
                : name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) ? Relationship().Replace(text, WithoutAddress)
                : Field().Replace(text, "$1QUOTE");
            return without == text ? bytes : Encoding.UTF8.GetBytes(without);
        }, name => isOpenDocument ? name.EndsWith("content.xml", StringComparison.Ordinal) || name.EndsWith("styles.xml", StringComparison.Ordinal)
            : name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)
                || (name.StartsWith("word/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)), cancel);
        File.Move(changed, copy, overwrite: true);
    }

    /// <summary>True for an older Word file with a picture or text from somewhere else, which can't be taken out here.</summary>
    public static bool AreIn(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".doc" or ".rtf") || new FileInfo(path).Length > LargestOldFile)
            return false;
        // The text is in one byte for each letter or in two. Without the zeros both look the same.
        var text = Encoding.Latin1.GetString(Array.FindAll(File.ReadAllBytes(path), b => b != 0));
        return OldField().IsMatch(text);
    }

    private static string WithoutAddress(Match relationship)
    {
        var text = relationship.Value;
        return External().IsMatch(text) && Loaded().IsMatch(text) ? Target().Replace(text, $"$1\"{Nowhere}\"") : text;
    }

    [GeneratedRegex(@"<(?:\w+:)?Relationship\b[^>]*>")]
    private static partial Regex Relationship();

    [GeneratedRegex("""\sTargetMode\s*=\s*["']External["']""", RegexOptions.IgnoreCase)]
    private static partial Regex External();

    // Not the ones to click, and not the other workbooks that formulas use, which Excel is told to leave alone.
    [GeneratedRegex("""\sType\s*=\s*["'][^"']*/(?!hyperlink["']|externalLinkPath["'])[^/"']*["']""", RegexOptions.IgnoreCase)]
    private static partial Regex Loaded();

    [GeneratedRegex("""(\sTarget\s*=\s*)(?:"[^"]*"|'[^']*')""")]
    private static partial Regex Target();

    [GeneratedRegex("""(<w:instrText\b[^>]*>\s*|\sw:instr\s*=\s*["']\s*)(?:INCLUDEPICTURE|INCLUDETEXT|IMPORT|INCLUDE|LINK|DDEAUTO|DDE)\b""", RegexOptions.IgnoreCase)]
    private static partial Regex Field();

    [GeneratedRegex("""(<(?!text:a\b|draw:a\b)[\w-]+:[\w-]+\b[^>]*?\sxlink:href\s*=\s*)(?:"(?:[a-z]+:)?//[^"]*"|'(?:[a-z]+:)?//[^']*')""", RegexOptions.IgnoreCase)]
    private static partial Regex InOpenDocument();

    [GeneratedRegex(@"(?:INCLUDEPICTURE|INCLUDETEXT|DDEAUTO)[^\x13-\x15]{0,200}?(?://|\\\\)|\\\*\\template\s[^}]{0,200}?//", RegexOptions.IgnoreCase)]
    private static partial Regex OldField();
}
