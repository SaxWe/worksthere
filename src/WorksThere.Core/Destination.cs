namespace WorksThere.Core;

public enum DestinationKind
{
    AnyPc,
    Discord,
    Email,
    Form,
    SpecificFormat,
}

/// <summary>
/// A place a photo can go, and what works there. To add a destination or change a
/// limit, edit <see cref="All"/>; the window builds its list from it.
/// </summary>
/// <param name="AcceptedAsIs">Formats that need no conversion if they are small enough.</param>
/// <param name="LimitBytes">Largest size that works there, or null for no limit.</param>
/// <param name="LimitCoversAllFiles">True when the limit is for all files together, as in an email.</param>
/// <param name="NameEnding">Added to the new file's name, so versions for different places are easy to tell apart.</param>
/// <param name="NeedsUpright">True when the rotation must be in the picture itself, not in a tag.</param>
public sealed record Destination(
    DestinationKind Kind,
    string Title,
    string Description,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    long? LimitBytes = null,
    bool LimitCoversAllFiles = false,
    string NameEnding = "",
    bool NeedsUpright = false)
{
    // Limits count 1 MB as 1,000,000 bytes, the stricter of the two common meanings.
    public const long Megabyte = 1_000_000;

    public static IReadOnlyList<Destination> All { get; } =
    [
        new(DestinationKind.AnyPc, "Open on Any PC", "High quality JPG",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png)),

        // Discord's free limit is 20 MB per file (August 2026):
        // https://support.discord.com/hc/en-us/articles/25444343291031-File-Attachments-FAQ
        new(DestinationKind.Discord, "Send on Discord", "Under 19 MB each",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP), 19 * Megabyte, NameEnding: "_discord"),

        // Mail services often allow 20 to 25 MB, and sending adds about a third.
        new(DestinationKind.Email, "Attach to an Email", "Under 14 MB altogether",
            Set(PhotoFormat.Jpeg, PhotoFormat.Png), 14 * Megabyte, LimitCoversAllFiles: true, NameEnding: "_email"),

        new(DestinationKind.Form, "Upload to a Form", "JPG under the size you type",
            Set(PhotoFormat.Jpeg), NameEnding: "_form", NeedsUpright: true),

        new(DestinationKind.SpecificFormat, "Just Pick a Format", "JPG, PNG or WebP",
            Set()),
    ];

    private static HashSet<PhotoFormat> Set(params PhotoFormat[] formats) => [.. formats];
}
