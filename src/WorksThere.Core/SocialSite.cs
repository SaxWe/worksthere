namespace WorksThere.Core;

public enum SocialSiteKind
{
    Discord,
    Telegram,
    Facebook,
    Instagram,
    X,
    WhatsApp,
    Reddit,
    Bluesky,
    TikTok,
    Snapchat,
    LinkedIn,
}

/// <summary>One option in a site's own setting, with the limits that come with it.</summary>
public sealed record SiteChoice(string Name, long? LimitBytes = null, PictureLimit? MaxPicture = null);

/// <summary>
/// A site under "Send on Social Media". To add one or change a limit, edit <see cref="All"/>.
/// Limits come from each site's own pages, checked in December 2026. Several only publish them
/// for programs that post there, and those are used when there is nothing for people.
/// </summary>
/// <param name="ChoiceTitle">Name of the setting only this site has, or null.</param>
/// <param name="Choices">Options for that setting, the usual one first. Always has at least one.</param>
/// <param name="Hint">Shown in the site's settings.</param>
public sealed record SocialSite(
    SocialSiteKind Kind,
    string Name,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    string Ending,
    string ShortEnding,
    string Hint,
    IReadOnlyList<SiteChoice> Choices,
    string? ChoiceTitle = null)
{
    private const long Megabyte = Core.Destination.Megabyte;

    public static IReadOnlyList<SocialSite> All { get; } =
    [
        // https://support.discord.com/hc/en-us/articles/25444343291031-File-Attachments-FAQ
        // Slightly under 20 MB, 50 MB and 1 GB, so nothing lands right on the edge.
        new(SocialSiteKind.Discord, "Discord", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_discord", "_di", "Photos stay a little under your plan's limit.",
            [
                new("Free (20 MB)", 19 * Megabyte),
                new("Nitro Basic (50 MB)", 49 * Megabyte),
                new("Nitro (1 GB)", 990 * Megabyte),
            ],
            "Discord Plan"),

        // https://core.telegram.org/bots/api#sendphoto and https://telegram.org/faq
        new(SocialSiteKind.Telegram, "Telegram", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_telegram", "_te", "Choose File if you attach it in Telegram as a file, so nothing needs to shrink.",
            [
                new("Photo (10 MB)", 10 * Megabyte, new(Sides: 10_000)),
                new("File (Full Size)"),
            ],
            "Send As"),

        // https://developers.facebook.com/docs/graph-api/reference/page/photos/
        new(SocialSiteKind.Facebook, "Facebook", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_facebook", "_fb", "Facebook takes photos up to 10 MB and makes its own smaller copies.",
            [new("Photo", 10 * Megabyte)]),

        // https://help.instagram.com/1631821640426723 (1080) and
        // https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (1440, 8 MB)
        new(SocialSiteKind.Instagram, "Instagram", Formats(PhotoFormat.Jpeg),
            "_instagram", "_ig", "Instagram shrinks anything wider, and may crop very tall or wide photos.",
            [
                new("Up to 1440 Pixels", 8 * Megabyte, new(Width: 1440)),
                new("Up to 1080 Pixels", 8 * Megabyte, new(Width: 1080)),
            ],
            "Photo Width"),

        // https://docs.x.com/x-api/media/quickstart/best-practices
        new(SocialSiteKind.X, "X (formerly Twitter)", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_x", "_x", "X takes photos up to 5 MB.",
            [new("Photo", 5 * Megabyte)]),

        // https://developers.facebook.com/documentation/business-messaging/whatsapp/business-phone-numbers/media
        new(SocialSiteKind.WhatsApp, "WhatsApp", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_whatsapp", "_wa", "Kept under 5 MB, the limit WhatsApp gives businesses. It gives no number for personal chats.",
            [new("Photo", 5 * Megabyte)]),

        // Reddit's help pages give no limit for photos in posts.
        new(SocialSiteKind.Reddit, "Reddit", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_reddit", "_re", "Reddit doesn't publish a size limit for photos. If one is refused, set a smaller size with Format/Resize.",
            [new("Photo")]),

        // https://github.com/bluesky-social/atproto/blob/main/packages/api/lexicons/app/bsky/embed/images.json (2 MB) and
        // https://github.com/bluesky-social/social-app/blob/main/src/lib/constants.ts (4000 pixels)
        new(SocialSiteKind.Bluesky, "Bluesky", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_bluesky", "_bs", "Bluesky takes photos up to 2 MB and 4000 pixels.",
            [new("Photo", 2 * Megabyte, new(LongSide: 4000))]),

        // https://developers.tiktok.com/docs/en/content-posting-api-media-transfer-guide (20 MB, "Maximum 1080p")
        new(SocialSiteKind.TikTok, "TikTok", Formats(PhotoFormat.Jpeg, PhotoFormat.WebP),
            "_tiktok", "_tt", "TikTok takes photos up to 1080p, which is 1080 × 1920 pixels.",
            [new("Photo", 20 * Megabyte, new(ShortSide: 1080, LongSide: 1920))]),

        // https://developers.snap.com/marketing-api/Public-Profile-API/ProfileAssetManagement
        new(SocialSiteKind.Snapchat, "Snapchat", Formats(PhotoFormat.Jpeg),
            "_snapchat", "_sc", "Snapchat takes photos up to 4320 × 7680 pixels. It doesn't publish a size limit in MB.",
            [new("Photo", null, new(Width: 4320, Height: 7680))]),

        // https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/images-api
        new(SocialSiteKind.LinkedIn, "LinkedIn", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_linkedin", "_li", "LinkedIn takes photos up to 36 megapixels.",
            [new("Photo", null, new(Pixels: 36_152_319))]),
    ];

    public static SocialSite Get(SocialSiteKind kind) => All.Single(s => s.Kind == kind);

    /// <summary>What works on this site with one of its choices.</summary>
    public Destination For(SiteChoice choice) => new(
        DestinationKind.Social, Name, AcceptedAsIs, choice.LimitBytes,
        MaxPicture: choice.MaxPicture, Ending: Ending, ShortEnding: ShortEnding);

    private static HashSet<PhotoFormat> Formats(params PhotoFormat[] formats) => [.. formats];
}
