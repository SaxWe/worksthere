namespace WorksThere.Core;

/// <summary>
/// Windows marks files that came from the internet, and Office doesn't run the macros in them. A new file made
/// from one gets the mark too. Only the mark itself: Windows also notes the website, which is nobody's business.
/// </summary>
internal static class InternetMark
{
    private const string Stream = ":Zone.Identifier";
    private const string Mark = "[ZoneTransfer]\r\nZoneId=3\r\n";

    public static bool Has(string path)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            // 3 is the internet and 4 is a site that Windows was told not to trust.
            return File.ReadLines(path + Stream).Any(l => l.Trim() is "ZoneId=3" or "ZoneId=4");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false; // Most files have none.
        }
    }

    /// <summary>Marks a new file, or the files in a new folder.</summary>
    public static void Add(string path)
    {
        if (!OperatingSystem.IsWindows())
            return;
        foreach (var file in Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : [path])
        {
            if (!IsNeededOn(Path.GetExtension(file)))
                continue;
            try
            {
                File.WriteAllText(file + Stream, Mark);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Memory cards and USB sticks often can't keep the mark.
            }
        }
    }

    /// <summary>False for pictures, videos and sound, which can't hold programs.</summary>
    public static bool IsNeededOn(string extension) =>
        FileKinds.Of("file" + extension) is not (FileKind.Photo or FileKind.Video or FileKind.Sound);
}
