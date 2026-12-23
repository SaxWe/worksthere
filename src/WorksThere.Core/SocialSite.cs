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
public sealed record SiteChoice(string Name, long? LimitBytes = null, PictureLimit? MaxPicture = null, VideoLimit? Video = null, bool IsSticker = false);

/// <summary>An option for the tallest photo a site should get.</summary>
public sealed record ShapeChoice(string Name, PhotoShape Shape);

/// <summary>
/// A site under "Send on Social Media". To add one or change a limit, edit <see cref="All"/>.
/// Limits come from each site's own pages, checked in December 2026. Several only publish them
/// for programs that post there, and those are used when there is nothing for people.
/// </summary>
/// <param name="ChoiceTitle">Name of the setting only this site has, or null.</param>
/// <param name="Choices">Options for that setting, the usual one first. Always has at least one.</param>
/// <param name="Shapes">Options for the tallest shape, or null when the site shows any shape in full.</param>
/// <param name="Hint">Shown in the site's settings.</param>
public sealed record SocialSite(
    SocialSiteKind Kind,
    string Name,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    string Ending,
    string ShortEnding,
    string Hint,
    IReadOnlyList<SiteChoice> Choices,
    string? ChoiceTitle = null,
    IReadOnlyList<ShapeChoice>? Shapes = null)
{
    private const long Megabyte = Core.Destination.Megabyte;

    private static readonly VideoLimit Reel = new(300 * Megabyte, new(Width: 1920), Minutes(15));

    private static ShapeChoice[] UpTo(double widest) =>
        [new("3:4 (Tallest)", new(3 / 4.0, widest)), new("4:5", new(4 / 5.0, widest)), new("1:1 (Square)", new(1, widest))];

    private static TimeSpan Minutes(int minutes) => TimeSpan.FromMinutes(minutes);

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
            "_telegram", "_te", "Choose File if you attach it in Telegram as a file, so nothing needs to shrink. For a sticker pack, choose Sticker and send the new files to @Stickers in Telegram.",
            [
                new("Photo or Video", 10 * Megabyte, new(Sides: 10_000), new(2000 * Megabyte)),
                new("File (Full Size)", Video: new(2000 * Megabyte)),
                // https://core.telegram.org/stickers
                new("Sticker", 512_000, Video: new(256_000), IsSticker: true),
            ],
            "Send As"),

        // https://developers.facebook.com/docs/graph-api/reference/page/photos/
        new(SocialSiteKind.Facebook, "Facebook", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_facebook", "_fb", "Facebook takes photos up to 10 MB and makes its own smaller copies. No limit was found for videos.",
            [new("Photo", 10 * Megabyte, Video: new())]),

        // https://help.instagram.com/1631821640426723 (1080) and
        // https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (1440, 8 MB)
        new(SocialSiteKind.Instagram, "Instagram", Formats(PhotoFormat.Jpeg),
            "_instagram", "_ig", "Instagram shrinks anything wider.",
            [
                new("Up to 1440 Pixels", 8 * Megabyte, new(Width: 1440), Reel),
                new("Up to 1080 Pixels", 8 * Megabyte, new(Width: 1080), Reel),
            ],
            "Photo Width", UpTo(1.91)),

        // https://docs.x.com/x-api/media/quickstart/best-practices
        new(SocialSiteKind.X, "X (formerly Twitter)", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_x", "_x", "X takes photos up to 5 MB, and videos up to 512 MB and 20 minutes.",
            [new("Photo", 5 * Megabyte, Video: new(512 * Megabyte, new(ShortSide: 720, LongSide: 1280), Minutes(20)))],
            // "Between 2:1 and 3:4": https://help.x.com/en/using-x/posting-gifs-and-pictures
            Shapes: UpTo(2)),

        // https://developers.facebook.com/documentation/business-messaging/whatsapp/business-phone-numbers/media
        new(SocialSiteKind.WhatsApp, "WhatsApp", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_whatsapp", "_wa", "Photos stay under 5 MB and videos under 16 MB, the limits WhatsApp gives businesses. It gives none for personal chats.",
            [new("Photo", 5 * Megabyte, Video: new(16 * Megabyte))]),

        // Reddit's help pages give no limit for photos in posts. For videos in comments:
        // https://support.reddithelp.com/hc/en-us/articles/48109333836692-How-do-I-add-video-in-comments
        new(SocialSiteKind.Reddit, "Reddit", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_reddit", "_re", "Reddit doesn't publish a size limit for photos. If one is refused, set a smaller size with Format/Resize.",
            [new("Photo", Video: new(990 * Megabyte))]),

        // https://github.com/bluesky-social/atproto/blob/main/packages/api/lexicons/app/bsky/embed/images.json (2 MB) and
        // https://github.com/bluesky-social/social-app/blob/main/src/lib/constants.ts (4000 pixels)
        new(SocialSiteKind.Bluesky, "Bluesky", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_bluesky", "_bs", "Bluesky takes photos up to 2 MB, and videos up to 300 MB and 10 minutes.",
            [new("Photo", 2 * Megabyte, new(LongSide: 4000), new(300 * Megabyte, null, Minutes(10)))]),

        // https://developers.tiktok.com/docs/en/content-posting-api-media-transfer-guide (20 MB, "Maximum 1080p")
        new(SocialSiteKind.TikTok, "TikTok", Formats(PhotoFormat.Jpeg, PhotoFormat.WebP),
            "_tiktok", "_tt", "TikTok takes photos up to 1080p, which is 1080 × 1920 pixels, and videos up to 10 minutes.",
            [new("Photo", 20 * Megabyte, new(ShortSide: 1080, LongSide: 1920), new(4000 * Megabyte, new(LongSide: 4096), Minutes(10)))]),

        // https://developers.snap.com/marketing-api/Public-Profile-API/ProfileAssetManagement
        new(SocialSiteKind.Snapchat, "Snapchat", Formats(PhotoFormat.Jpeg),
            "_snapchat", "_sc", "Snapchat takes photos up to 4320 × 7680 pixels. Videos longer than 5 minutes are too long.",
            [new("Photo", null, new(Width: 4320, Height: 7680), new(990 * Megabyte, null, Minutes(5)))]),

        // https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/images-api and videos-api
        new(SocialSiteKind.LinkedIn, "LinkedIn", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_linkedin", "_li", "LinkedIn takes photos up to 36 megapixels, and videos up to 500 MB and 30 minutes.",
            [new("Photo", null, new(Pixels: 36_152_319), new(500 * Megabyte, null, Minutes(30)))]),
    ];

    public static SocialSite Get(SocialSiteKind kind) => All.Single(s => s.Kind == kind);

    /// <summary>What works on this site with one of its choices.</summary>
    public Destination For(SiteChoice choice, PhotoShape? shape = null) => new(
        DestinationKind.Social, Name, AcceptedAsIs, choice.LimitBytes,
        MaxPicture: choice.MaxPicture, Ending: choice.IsSticker ? "_sticker" : Ending, ShortEnding: choice.IsSticker ? "_st" : ShortEnding,
        Video: choice.Video, Shape: shape ?? Shapes?[0].Shape, MakesStickers: choice.IsSticker);

    private static HashSet<PhotoFormat> Formats(params PhotoFormat[] formats) => [.. formats];
}
