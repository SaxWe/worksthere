using System.Text.RegularExpressions;

namespace WorksThere.Core;

/// <summary>Turns what a person types into a name that Windows accepts.</summary>
public static partial class FileNames
{
    /// <summary>Leaves room for a number and the extension.</summary>
    public const int LongestTyped = 200;

    // Written out, because the list that .NET gives depends on the system it runs on.
    private const string Forbidden = "\\/:*?\"<>|";

    public static bool HasForbidden(string name) => name.Any(IsForbidden);

    private static bool IsForbidden(char c) => Forbidden.Contains(c) || char.IsControl(c);

    /// <summary>A name without extension, or null when nothing usable is left.</summary>
    public static string? Clean(string? typed)
    {
        var name = string.Concat((typed ?? "").Where(c => !IsForbidden(c))).Trim();
        // The app adds the ending that fits the new file.
        if (FileKinds.Of(name) is not null)
            name = Path.GetFileNameWithoutExtension(name);
        if (name.Length > LongestTyped)
            name = name[..(char.IsHighSurrogate(name[LongestTyped - 1]) ? LongestTyped - 1 : LongestTyped)];
        name = name.TrimEnd('.', ' '); // Windows drops these.
        if (ReservedName().IsMatch(name))
            name = "_" + name;
        return name.Length == 0 ? null : name;
    }

    /// <summary>Names that stand for devices, such as CON, with anything after a dot.</summary>
    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])\s*(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedName();
}
