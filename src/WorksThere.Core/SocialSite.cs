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

/// <summary>
/// A site under "Ready for Social Media". To add one or change a limit, edit <see cref="All"/>.
/// Limits come from each site's own pages, checked in December 2026. Several only publish them
/// for programs that post there, and those are used when there is nothing for people. A few only
/// come from guides, which is noted beside them.
/// </summary>
/// <param name="ChoiceTitle">Name of the setting only this site has, or null.</param>
/// <param name="Choices">Options for that setting, the usual one first. Always has at least one.</param>
/// <param name="Shape">The shapes of photos the site shows in full, or null when it shows any.</param>
/// <param name="ShapeHint">Says which shapes those are.</param>
/// <param name="BestPhoto">The size a site makes the best use of. Larger ones still work there, so it can be turned off.</param>
/// <param name="BestVideo">The same for videos.</param>
/// <param name="BestPhotoShape">The shape that fills the most of a phone's screen there. Only used when the person asks to crop.</param>
/// <param name="BestVideoShape">The same for videos.</param>
/// <param name="TakesDocuments">True when PDFs can be sent there. Elsewhere their pages become pictures.</param>
/// <param name="LargestDocument">Largest document, or null for the same limit as photos.</param>
/// <param name="TakesSound">True when sound files can be sent there.</param>
/// <param name="LargestPng">PNGs above this look better as JPGs there.</param>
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
    PictureShape? Shape = null,
    string? ShapeHint = null,
    PictureLimit? BestPhoto = null,
    PictureLimit? BestVideo = null,
    long? LargestPng = null,
    PictureShape? BestPhotoShape = null,
    PictureShape? BestVideoShape = null,
    bool TakesDocuments = false,
    long? LargestDocument = null,
    bool TakesSound = false)
{
    private const long Megabyte = Core.Destination.Megabyte;

    // Short side and long side, whichever way the picture is turned.
    private static readonly PictureLimit FullHd = new(ShortSide: 1080, LongSide: 1920);
    private static readonly PictureLimit Hd = new(ShortSide: 720, LongSide: 1280);

    private static readonly PictureShape Portrait34 = PictureShape.Exactly(3, 4);
    private static readonly PictureShape Portrait45 = PictureShape.Exactly(4, 5);
    private static readonly PictureShape Portrait916 = PictureShape.Exactly(9, 16);

    // Nearly every site stops at 60 frames per second.
    private static VideoLimit Videos(long? bytes, PictureLimit? max = null, double? minutes = null, double frames = 60) =>
        new(bytes, max, minutes is { } length ? TimeSpan.FromMinutes(length) : null, frames);

    public static IReadOnlyList<SocialSite> All { get; } =
    [
        // https://support.discord.com/hc/en-us/articles/25444343291031-File-Attachments-FAQ
        // Slightly under 20 MB, 50 MB and 1 GB, so nothing lands right on the edge.
        new(SocialSiteKind.Discord, "Discord", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_discord", "_di", "Files stay a little under your plan's limit. HEIC, TIFF, BMP and AVIF photos are always converted, because they may not show in the chat.",
            [
                new("Free (20 MB)", 19 * Megabyte, Video: Videos(19 * Megabyte)),
                new("Nitro Basic (50 MB)", 49 * Megabyte, Video: Videos(49 * Megabyte)),
                new("Nitro (1 GB)", 990 * Megabyte, Video: Videos(990 * Megabyte)),
            ],
            "Discord Plan", TakesDocuments: true, TakesSound: true),

        // https://core.telegram.org/bots/api#sendphoto and https://telegram.org/faq
        // Telegram's own apps send HD photos at 2560: PhotoSideLimit in
        // https://github.com/telegramdesktop/tdesktop/blob/dev/Telegram/SourceFiles/storage/localimageloader.cpp
        new(SocialSiteKind.Telegram, "Telegram", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_telegram", "_te", "Pick HD when you send a photo in Telegram, or it gets smaller. Choose File if you attach it as a file, so nothing needs to shrink. For a sticker pack, choose Sticker and send the new files to @Stickers in Telegram.",
            [
                new("Photo or Video", 10 * Megabyte, new(Sides: 10_000), Videos(2000 * Megabyte)),
                new("File (Full Size)", Video: Videos(2000 * Megabyte, frames: 1000)),
                // https://core.telegram.org/stickers
                new("Sticker", 512_000, Video: new(256_000), IsSticker: true),
            ],
            "Send As", BestPhoto: new(LongSide: 2560), TakesDocuments: true, LargestDocument: 2000 * Megabyte, TakesSound: true),

        // https://developers.facebook.com/docs/graph-api/reference/page/photos/ (10 MB, and PNGs under 1 MB)
        // https://developers.facebook.com/documentation/video-api/guides/reels-publishing (1080 × 1920, 60 FPS)
        // From guides: 2048 for photos and the shapes.
        new(SocialSiteKind.Facebook, "Facebook", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_facebook", "_fb", "Facebook takes photos up to 10 MB. PNGs over 1 MB become JPGs, because Facebook blurs them. No size limit was found for videos.",
            [new("Photo", 10 * Megabyte, Video: Videos(null))],
            Shape: new(4 / 5.0, 1.91, PhotosOnly: true), ShapeHint: "Photos from 4:5 to 1.91:1 show in full there.",
            BestPhoto: new(LongSide: 2048), BestVideo: FullHd, LargestPng: 1 * Megabyte,
            BestPhotoShape: Portrait45, BestVideoShape: Portrait916),

        // https://help.instagram.com/1631821640426723 (1080) and
        // https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (1440, 8 MB, 300 MB)
        // From guides: 3:4 and 20 minutes.
        new(SocialSiteKind.Instagram, "Instagram", Formats(PhotoFormat.Jpeg),
            "_instagram", "_ig", "Instagram shrinks anything wider. Videos can be 20 minutes, but it doesn't recommend ones over 3 minutes to new people.",
            [
                new("Up to 1440 Pixels", 8 * Megabyte, new(Width: 1440), Videos(300 * Megabyte, new(Width: 1920), 20)),
                new("Up to 1080 Pixels", 8 * Megabyte, new(Width: 1080), Videos(300 * Megabyte, new(Width: 1920), 20)),
            ],
            "Photo Width", new(3 / 4.0, 1.91, PhotosOnly: true), "Photos from 3:4 to 1.91:1 show in full there.", BestVideo: FullHd,
            BestPhotoShape: Portrait34, BestVideoShape: Portrait916),

        // https://help.x.com/en/using-x/x-videos and https://docs.x.com/x-api/media/quickstart/best-practices
        // "Between 2:1 and 3:4": https://help.x.com/en/using-x/posting-gifs-and-pictures
        // From guides: 4096 for photos.
        new(SocialSiteKind.X, "X (formerly Twitter)", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_x", "_x", "X takes photos up to 5 MB. Free accounts can post videos up to 512 MB and 2 minutes 20 seconds, and Premium up to 16 GB and 4 hours.",
            [
                new("Free", 5 * Megabyte, new(LongSide: 4096), Videos(512 * Megabyte, Hd, 140 / 60.0)),
                new("Premium", 5 * Megabyte, new(LongSide: 4096), Videos(15_900 * Megabyte, FullHd, 240)),
            ],
            "X Account", new(3 / 4.0, 2, PhotosOnly: true), "Photos from 3:4 to 2:1 show in full there.",
            BestPhotoShape: Portrait34),

        // https://developers.facebook.com/documentation/business-messaging/whatsapp/business-phone-numbers/media (5 MB)
        // From guides: 4096 for photos, and 64 MB and 720p for videos.
        new(SocialSiteKind.WhatsApp, "WhatsApp", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_whatsapp", "_wa", "Pick HD when you send it in WhatsApp, or it gets smaller. Photos stay under 5 MB and videos under 64 MB.",
            [new("Photo", 5 * Megabyte, new(LongSide: 4096), Videos(64 * Megabyte))], BestVideo: Hd, TakesDocuments: true, LargestDocument: 100 * Megabyte, TakesSound: true),

        // From guides: 20 MB for photos, 15 minutes and 1080p for videos, and the shape. The 1 GB is for videos in comments:
        // https://support.reddithelp.com/hc/en-us/articles/48109333836692-How-do-I-add-video-in-comments
        new(SocialSiteKind.Reddit, "Reddit", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_reddit", "_re", "Reddit takes photos up to 20 MB, and videos up to 1 GB and 15 minutes. In comments, videos can only be 3 minutes.",
            [new("Photo", 20 * Megabyte, Video: Videos(990 * Megabyte, minutes: 15))],
            Shape: new(4 / 5.0, 1000, PhotosOnly: true), ShapeHint: "Photos taller than 4:5 are cut off until someone taps them.", BestVideo: FullHd,
            BestPhotoShape: Portrait45, BestVideoShape: Portrait45),

        // https://github.com/bluesky-social/atproto/blob/main/packages/api/lexicons/app/bsky/embed/images.json (2 MB) and
        // https://github.com/bluesky-social/social-app (4000 pixels, and what its app does to videos)
        new(SocialSiteKind.Bluesky, "Bluesky", Formats(PhotoFormat.Jpeg, PhotoFormat.Png, PhotoFormat.WebP),
            "_bluesky", "_bs", "Bluesky takes photos up to 2 MB, and videos up to 300 MB and 10 minutes, at 30 frames per second.",
            [new("Photo", 2 * Megabyte, new(LongSide: 4000), Videos(300 * Megabyte, null, 10, 30))],
            Shape: new(1 / 2.0, 1000, PhotosOnly: true), ShapeHint: "Photos up to twice as tall as they are wide show in full there. Many phone screenshots are taller.",
            BestVideo: new(LongSide: 1920), BestPhotoShape: Portrait916, BestVideoShape: Portrait916),

        // https://developers.tiktok.com/docs/en/content-posting-api-media-transfer-guide (20 MB, "Maximum 1080p", 4 GB)
        // From guides: 60 minutes, and 1080 × 1920 for videos.
        new(SocialSiteKind.TikTok, "TikTok", Formats(PhotoFormat.Jpeg, PhotoFormat.WebP),
            "_tiktok", "_tt", "TikTok takes photos up to 1080 × 1920 pixels, and videos up to 4 GB and 60 minutes.",
            [new("Photo", 20 * Megabyte, FullHd, Videos(4000 * Megabyte, new(LongSide: 4096), 60))],
            ShapeHint: "Other shapes show in full there, with bars around them.", BestVideo: FullHd,
            BestPhotoShape: Portrait916, BestVideoShape: Portrait916),

        // https://help.snapchat.com/hc/en-us/articles/7012310003348-How-to-Post-a-Snap-to-My-Story-from-the-Web (60 seconds, 9:16) and
        // https://developers.snap.com/marketing-api/Public-Profile-API/ProfileAssetManagement (1 GB, 4320 × 7680)
        new(SocialSiteKind.Snapchat, "Snapchat", Formats(PhotoFormat.Jpeg),
            "_snapchat", "_sc", "Snapchat stories are 1080 × 1920 pixels, and videos up to 60 seconds.",
            [new("Photo", null, new(Width: 4320, Height: 7680), Videos(990 * Megabyte, null, 1))],
            Shape: PictureShape.Exactly(9, 16), ShapeHint: "Snapchat shows 9:16 and crops other shapes by itself.",
            BestPhoto: FullHd, BestVideo: FullHd),

        // https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/images-api (36 megapixels)
        // Quoted from LinkedIn's help pages: the shapes, 5 MB, 5 GB and 15 minutes.
        new(SocialSiteKind.LinkedIn, "LinkedIn", Formats(PhotoFormat.Jpeg, PhotoFormat.Png),
            "_linkedin", "_li", "LinkedIn takes photos up to 5 MB, and videos up to 5 GB and 15 minutes.",
            [new("Photo", 5 * Megabyte, new(Pixels: 36_152_319), Videos(4990 * Megabyte, new(LongSide: 4096), 15))],
            Shape: new(4 / 5.0, 3, PhotosOnly: true), ShapeHint: "Photos from 4:5 to 3:1 show in full there.", BestVideo: FullHd,
            TakesDocuments: true, LargestDocument: 100 * Megabyte), // https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/documents-api
    ];

    public static SocialSite Get(SocialSiteKind kind) => All.Single(s => s.Kind == kind);

    /// <summary>What works on this site with one of its choices.</summary>
    /// <param name="prefersBest">Whether files also shrink to the size the site makes the best use of.</param>
    public Destination For(SiteChoice choice, bool prefersBest = true) => new(
        DestinationKind.Social, Name, AcceptedAsIs, choice.LimitBytes,
        MaxPicture: prefersBest && IsShrunk(choice) ? PictureLimit.Both(choice.MaxPicture, BestPhoto) : choice.MaxPicture,
        Ending: choice.IsSticker ? "_sticker" : Ending, ShortEnding: choice.IsSticker ? "_st" : ShortEnding,
        Video: prefersBest && choice.Video is { } video ? video with { MaxPicture = PictureLimit.Both(video.MaxPicture, BestVideo) } : choice.Video,
        Shape: choice.IsSticker ? null : Shape, MakesStickers: choice.IsSticker,
        KeepsGifs: Kind == SocialSiteKind.Discord, LargestPng: LargestPng, KeepsTransparency: Kind == SocialSiteKind.Discord,
        TakesDocuments: TakesDocuments && !choice.IsSticker, LargestDocument: LargestDocument,
        TakesSound: TakesSound && !choice.IsSticker,
        BestPhotoShape: choice.IsSticker ? null : BestPhotoShape, BestVideoShape: choice.IsSticker ? null : BestVideoShape);

    // Telegram's files and stickers aren't sent as photos.
    private static bool IsShrunk(SiteChoice choice) => !choice.IsSticker && choice.LimitBytes is not null || choice.MaxPicture is not null;

    private static HashSet<PhotoFormat> Formats(params PhotoFormat[] formats) => [.. formats];
}
