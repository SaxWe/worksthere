namespace WorksThere.Core;

public enum DestinationKind
{
    Everywhere,
    Social,
    Email,
    FormatResize,
}

/// <summary>What a place takes when it's a video.</summary>
/// <param name="MaxLength">Longer videos are still converted, with a note that they are too long.</param>
public sealed record VideoLimit(long? Bytes = null, PictureLimit? MaxPicture = null, TimeSpan? MaxLength = null);

/// <summary>
/// A place a file can go, and what works there. To add a destination or change a
/// limit, edit <see cref="All"/>; the window builds its list from it.
/// </summary>
/// <param name="AcceptedAsIs">Formats that need no conversion if they are small enough.</param>
/// <param name="LimitBytes">Largest size that works there unless the person sets another, or null for no limit.</param>
/// <param name="LimitCoversAllFiles">True when the limit is for all files together, as in an email.</param>
/// <param name="MaxPicture">Largest width and height that work there, or null for no limit.</param>
/// <param name="Video">Limits for videos where they differ from the ones for photos.</param>
/// <param name="Shape">Shapes that show in full there or that the person picked, or null for any.</param>
/// <param name="MakesStickers">True when files become Telegram stickers.</param>
/// <param name="Ending">What new file names get, such as "_email", and a shorter version of it.</param>
public sealed record Destination(
    DestinationKind Kind,
    string Title,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    long? LimitBytes = null,
    bool LimitCoversAllFiles = false,
    PictureLimit? MaxPicture = null,
    string Ending = "",
    string ShortEnding = "",
    VideoLimit? Video = null,
    PictureShape? Shape = null,
    bool MakesStickers = false)
{
    // Limits count 1 MB as 1,000,000 bytes, the stricter of the two common meanings.
    public const long Megabyte = 1_000_000;

    public static IReadOnlyList<Destination> All { get; } =
    [
        new(DestinationKind.Everywhere, "Works Everywhere",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png)),

        // The limits depend on the site. They are in SocialSite.
        new(DestinationKind.Social, "Send on Social Media",
            Set(PhotoFormat.Jpeg)),

        // Mail services often allow 20 to 25 MB, and sending adds about a third.
        new(DestinationKind.Email, "Attach to an Email",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png), 14 * Megabyte, LimitCoversAllFiles: true,
            Ending: "_email", ShortEnding: "_em"),

        // The ending is only used when the size or shape can change, because a new format shows already.
        new(DestinationKind.FormatResize, "Format/Resize",
            Set(), Ending: "_resized", ShortEnding: "_rs"),
    ];

    private static HashSet<PhotoFormat> Set(params PhotoFormat[] formats) => [.. formats];
}
