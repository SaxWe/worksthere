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
public sealed record VideoLimit(long? Bytes = null, PictureLimit? MaxPicture = null, TimeSpan? MaxLength = null, double? MaxFrameRate = null);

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
/// <param name="BestPhotoShape">What a photo becomes when the person asks to crop it, or null for the nearest shape that shows in full.</param>
/// <param name="BestVideoShape">The same for videos.</param>
/// <param name="MakesStickers">True when files become Telegram stickers.</param>
/// <param name="KeepsGifs">True when a GIF plays there by itself, so it doesn't become a video.</param>
/// <param name="LargestPng">PNGs above this become JPGs, or null when any PNG is fine.</param>
/// <param name="KeepsTransparency">True when photos with see-through parts become PNGs.</param>
/// <param name="TakesDocuments">True when PDFs can be sent there. Elsewhere their pages become pictures.</param>
/// <param name="LargestDocument">Largest document, or null for the same limit as photos.</param>
/// <param name="TakesSound">True when sound files can be sent there.</param>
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
    bool MakesStickers = false,
    bool KeepsGifs = false,
    long? LargestPng = null,
    bool KeepsTransparency = false,
    PictureShape? BestPhotoShape = null,
    PictureShape? BestVideoShape = null,
    bool TakesDocuments = false,
    long? LargestDocument = null,
    bool TakesSound = false)
{
    /// <summary>What cropping or adding borders gives, or null when there is nothing to aim for.</summary>
    public PictureShape? ShapeFor(bool isVideo) => isVideo
        ? BestVideoShape ?? (Shape is { PhotosOnly: false } ? Shape : null)
        : BestPhotoShape ?? Shape;

    // Limits count 1 MB as 1,000,000 bytes, the stricter of the two common meanings.
    public const long Megabyte = 1_000_000;

    public static IReadOnlyList<Destination> All { get; } =
    [
        new(DestinationKind.Everywhere, "Works Everywhere",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png), KeepsGifs: true, TakesDocuments: true, TakesSound: true),

        // The limits depend on the site. They are in SocialSite.
        new(DestinationKind.Social, "Ready for Social Media",
            Set(PhotoFormat.Jpeg)),

        // Mail services often allow 20 to 25 MB, and sending adds about a third.
        new(DestinationKind.Email, "Attach to an Email",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png), 14 * Megabyte, LimitCoversAllFiles: true, KeepsGifs: true, TakesDocuments: true, TakesSound: true,
            Ending: "_email", ShortEnding: "_em"),

        // Photos and videos with a new width or height say "_resized" instead. NameEndings does that.
        new(DestinationKind.FormatResize, "Format/Resize",
            Set(), TakesSound: true, Ending: "_converted", ShortEnding: "_cv"),
    ];

    private static HashSet<PhotoFormat> Set(params PhotoFormat[] formats) => [.. formats];
}
