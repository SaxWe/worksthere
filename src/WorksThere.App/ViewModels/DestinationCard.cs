using CommunityToolkit.Mvvm.ComponentModel;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>One card under "Destination", with the choices behind its cog.</summary>
public sealed partial class DestinationCard : ObservableObject
{
    private static readonly (PhotoQuality Quality, string Name)[] Qualities =
    [
        (PhotoQuality.Low, "Low"),
        (PhotoQuality.Medium, "Medium"),
        (PhotoQuality.High, "High"),
        (PhotoQuality.Highest, "Highest"),
    ];

    private static readonly (PhotoFormat Format, string Name)[] Formats =
    [
        (PhotoFormat.Jpeg, "JPG"),
        (PhotoFormat.Png, "PNG"),
        (PhotoFormat.WebP, "WebP"),
        (PhotoFormat.Avif, "AVIF"),
        (PhotoFormat.Tiff, "TIFF"),
        (PhotoFormat.Bmp, "BMP"),
    ];

    // Made once, because a list that is replaced while in use loses what was picked.
    private static readonly Dictionary<SocialSiteKind, string[]> SiteChoiceNames =
        SocialSite.All.ToDictionary(s => s.Kind, s => s.Choices.Select(c => c.Name).ToArray());

    private static readonly (VideoFormat Format, string Name)[] VideoKinds =
    [
        (VideoFormat.Mp4, "MP4 Video"),
        (VideoFormat.Mov, "MOV Video"),
        (VideoFormat.Mkv, "MKV Video"),
        (VideoFormat.WebM, "WebM Video"),
        (VideoFormat.Gif, "GIF Without Sound"),
        (VideoFormat.Mp3, "MP3 Sound Only"),
        (VideoFormat.M4a, "M4A Sound Only"),
        (VideoFormat.Wav, "WAV Sound Only"),
        (VideoFormat.Flac, "FLAC Sound Only"),
    ];

    private static readonly (VideoFormat Format, string Name)[] SoundKinds =
        [(VideoFormat.Mp3, "MP3"), (VideoFormat.M4a, "M4A"), (VideoFormat.Wav, "WAV"), (VideoFormat.Flac, "FLAC")];

    private static readonly (SheetFormat Format, string Name)[] SheetKinds = [(SheetFormat.Excel, "Excel"), (SheetFormat.Csv, "CSV")];

    private static readonly (TextFormat Format, string Name)[] TextKinds =
        [(TextFormat.Html, "HTML"), (TextFormat.Markdown, "Markdown"), (TextFormat.Epub, "EPUB"), (TextFormat.PlainText, "Plain Text")];

    private static readonly (VideoEncoding Encoding, string Name)[] Encodings =
        [(VideoEncoding.H264, "H.264"), (VideoEncoding.H265, "H.265"), (VideoEncoding.Vp9, "VP9"), (VideoEncoding.Av1, "AV1")];

    private static readonly int[] FrameRates = [60, 30, 25, 24, 15];

    // One list for each kind of video, kept for the same reason.
    private static readonly Dictionary<VideoFormat, string[]> EncodingsFor = Enum.GetValues<VideoFormat>()
        .ToDictionary(f => f, f => VideoEncodings.For(f).Select(e => Encodings.Single(n => n.Encoding == e).Name).ToArray());

    private const string Automatic = "Automatic";
    private const string Pdf = "PDF";

    private static readonly (PaperSize Paper, string Name)[] Papers =
        [(PaperSize.FitPhoto, "Fit Photo"), (PaperSize.Letter, "Letter"), (PaperSize.A4, "A4")];

    private const string Recommended = "Recommended";
    private const string Original = "Original";
    private const string Custom = "Custom";
    private const string FreeCrop = "Free Crop";

    private static readonly (string Name, PictureShape Shape)[] Ratios =
    [
        ("1:1", PictureShape.Exactly(1, 1)),
        ("4:5", PictureShape.Exactly(4, 5)),
        ("3:4", PictureShape.Exactly(3, 4)),
        ("9:16", PictureShape.Exactly(9, 16)),
        ("16:9", PictureShape.Exactly(16, 9)),
    ];

    private static readonly string[] RatioNames = [Original, .. Ratios.Select(r => r.Name), FreeCrop, Custom];
    private static readonly string[] SiteRatioNames = [Recommended, .. RatioNames];

    // The number in names such as 1080p is the shorter side, so it also fits upright pictures.
    private static readonly (string Name, uint ShortSide)[] Resolutions =
        [("4K", 2160), ("1440p", 1440), ("1080p", 1080), ("720p", 720), ("480p", 480)];

    private static readonly string[] AllResolutionNames = [Original, .. Resolutions.Select(r => r.Name), Custom];
    private static readonly string[] BestResolutionNames = [Recommended, .. AllResolutionNames];
    private static readonly string[] AllFormatNames = [.. Formats.Select(f => f.Name), Pdf];

    // Only formats that show in the chat.
    private static readonly string[] DiscordFormatNames = [Automatic, "JPG", "PNG", "WebP"];

    private static readonly (EmailPhotos Photos, string Name)[] EmailFormats =
        [(EmailPhotos.Automatic, Automatic), (EmailPhotos.Original, Original), (EmailPhotos.Jpeg, "JPG")];
    private static readonly string[] EmailFormatNames = [.. EmailFormats.Select(f => f.Name)];
    private static readonly string[] EmailVideoNames = [Original, "MP4 Video"];

    private readonly Destination _destination;
    private readonly AppSettings _settings;
    private readonly Action<DestinationCard> _changed;
    private bool _showing;
    private string[]? _videoKindNames;

    /// <param name="changed">Called after every choice.</param>
    public DestinationCard(Destination destination, AppSettings settings, Action<DestinationCard> changed)
    {
        _destination = destination;
        _settings = settings;
        _changed = changed;
        ShowSavedSize();
    }

    /// <summary>What works there with the current choices, except typed sizes.</summary>
    public Destination Destination => AsksSite
        ? PickedSite.For(PickedChoice, prefersBest: Resolution == Recommended) with
        {
            Shape = PickedShape,
            BestPhotoShape = Shape == Recommended ? PickedSite.BestPhotoShape : null,
            BestVideoShape = Shape == Recommended ? PickedSite.BestVideoShape : null,
            AcceptedAsIs = AcceptedAsIs,
            KeepsTransparency = PicksFormat,
        }
        : IsEmail && _settings.EmailPhotos == EmailPhotos.Jpeg ? _destination with { AcceptedAsIs = new HashSet<PhotoFormat> { PhotoFormat.Jpeg } }
        : _destination with { Shape = PickedShape };

    // Someone who picks PNG for Discord wants PNGs, also when a JPG would do.
    private IReadOnlySet<PhotoFormat> AcceptedAsIs =>
        IsDiscord && _settings.DiscordPhotos is { } format ? new HashSet<PhotoFormat> { format } : PickedSite.AcceptedAsIs;

    private bool PicksFormat => IsDiscord && _settings.DiscordPhotos is null;
    private bool IsDiscord => AsksSite && _settings.Site == SocialSiteKind.Discord;
    private bool IsEmail => Kind == DestinationKind.Email;

    /// <summary>Whether photos or videos keep the format they have, instead of getting the picked one.</summary>
    public bool KeepsPhotoFormat => IsEmail && _settings.EmailPhotos == EmailPhotos.Original;
    public bool KeepsVideoFormat => IsEmail && _settings.EmailKeepsVideos;
    public DestinationKind Kind => _destination.Kind;
    public string Title => _destination.Title;
    public string SettingsName => (AsksSite ? PickedSite.Name : Title) + " Settings";

    /// <summary>Names the destination above a preview.</summary>
    public string PreviewText => (AsksSite ? PickedSite.Name : Title) + ". Nothing is saved yet.";

    public bool AsksSite => Kind == DestinationKind.Social;
    public bool AsksChoice => AsksSite && PickedSite.ChoiceTitle is not null;
    public bool AsksZip => Kind == DestinationKind.Email;
    public bool AsksCombine => AsksFormat;
    public bool AsksPaper => PickedPdf is not null;

    /// <summary>How photos become PDFs, or null when they become pictures.</summary>
    public PdfOptions? PickedPdf => AsksFormat && (_settings.PhotosAsPdf || _settings.CombinePdf) ? new(_settings.Paper, _settings.CombinePdf) : null;

    /// <summary>Whether the aspect ratio and resolution can be picked. An email's limit decides them, and stickers have their own.</summary>
    public bool AsksPicture => Kind != DestinationKind.Email && !(AsksSite && PickedChoice.IsSticker);
    public bool AsksRatio => AsksPicture && Shape == Custom;
    public bool IsFreeCrop => AsksPicture && Shape == FreeCrop;
    public bool AsksFix => AsksPicture && (PickedShape is { IsFree: false } || Shape == Recommended);
    public bool AsksPixels => AsksPicture && Resolution == Custom;
    public bool AsksSize => Kind == DestinationKind.Email || AsksFormat;
    public bool AsksFormat => Kind == DestinationKind.FormatResize;
    public bool AsksPhotoFormat => AsksFormat || IsDiscord || IsEmail;
    public bool AsksAdvanced => AsksFormat && VideoEncodings.For(PickedVideoFormat).Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAdvancedChoices))]
    public partial bool ShowsAdvanced { get; set; }

    public bool ShowsAdvancedChoices => AsksAdvanced && ShowsAdvanced;
    public bool AsksVideoKind => AsksFormat || IsDiscord || IsEmail;
    public bool AsksQuality => Kind == DestinationKind.Everywhere || (AsksSite && !PickedChoice.IsSticker)
        || (AsksFormat && !(PickedFormat.IsLossless() && VideosIgnoreQuality && PickedSoundFormat.IsLossless()));
    private bool VideosIgnoreQuality =>
        PickedVideoFormat == VideoFormat.Gif || PickedVideoFormat.IsLossless() || PickedVideoRate is not null;

    /// <summary>What the person gets with the current choices.</summary>
    public string Description
    {
        get
        {
            var text = string.Join(", ", ((string[])[MainDescription, .. AsksPicture ? PictureParts() : []]).Where(p => p.Length > 0));
            return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
        }
    }

    // The kinds of files in the list. Photos when it's empty, so the card always shows where to pick a format.
    private HashSet<FileKind> _kinds = [FileKind.Photo];

    /// <summary>Shows a format list on the card for each kind of file in the list.</summary>
    public void ShowFormatsFor(IEnumerable<string> paths)
    {
        // Pages of a PDF become pictures.
        HashSet<FileKind> kinds = [.. paths.Select(FileKinds.Of).OfType<FileKind>().Select(k => k == FileKind.Pdf ? FileKind.Photo : k)];
        if (kinds.Count == 0)
            kinds.Add(FileKind.Photo);
        if (!AsksFormat || kinds.SetEquals(_kinds))
            return;
        _kinds = kinds;
        OnPropertyChanged(nameof(ListsPhotos));
        OnPropertyChanged(nameof(ListsVideos));
        OnPropertyChanged(nameof(ListsSound));
        OnPropertyChanged(nameof(ListsSheets));
        OnPropertyChanged(nameof(ListsText));
        OnPropertyChanged(nameof(Description));
    }

    public bool ListsPhotos => AsksFormat && _kinds.Contains(FileKind.Photo);
    public bool ListsVideos => AsksFormat && _kinds.Contains(FileKind.Video);
    public bool ListsSound => AsksFormat && _kinds.Contains(FileKind.Sound);
    public bool ListsSheets => AsksFormat && _kinds.Contains(FileKind.Sheet);
    public bool ListsText => AsksFormat && _kinds.Contains(FileKind.Text);

    private string MainDescription => Kind switch
    {
        DestinationKind.Everywhere => "JPG or MP4, for almost any device",
        DestinationKind.Social => SiteLimits,
        DestinationKind.Email => $"Under {Sizes.Describe(LimitBytes!.Value)} altogether",
        _ => string.Join(", ", FormatParts()),
    };

    /// <summary>The largest photos and videos the picked site takes. Most sites take much larger videos than photos.</summary>
    private string SiteLimits => (PickedChoice.LimitBytes, PickedChoice.Video?.Bytes) switch
    {
        (null, null) => $"{Quality} quality JPG or MP4",
        ({ } photos, { } videos) when photos == videos => $"Under {Sizes.Describe(photos)} each",
        ({ } photos, { } videos) => (PickedChoice.IsSticker ? "Stickers" : "Photos") + $" under {Sizes.Describe(photos)}, videos under {Sizes.Describe(videos)}",
        ({ } photos, null) => $"Photos under {Sizes.Describe(photos)}",
        (null, { } videos) => $"Videos under {Sizes.Describe(videos)}",
    };

    private IEnumerable<string> FormatParts()
    {
        // The formats themselves are in lists right below this.
        if (Combine)
            yield return "One PDF";
        if ((ListsPhotos && !PickedFormat.IsLossless()) || (ListsVideos && !VideosIgnoreQuality) || (ListsSound && !PickedSoundFormat.IsLossless()))
            yield return Quality.ToLowerInvariant() + " quality";
        if (LimitBytes is { } limit)
            yield return $"under {Sizes.Describe(limit)} each";
    }

    private IEnumerable<string> PictureParts()
    {
        if (PickedShape is not null && Shape != Recommended)
            yield return Shape == FreeCrop ? "free crop" : Shape == Custom ? $"{Picture.RatioWidth}:{Picture.RatioHeight}" : Shape;
        if (PickedResolution is { } max)
            yield return Resolution != Custom ? Resolution : max switch
            {
                { Width: { } width, Height: { } height } => $"up to {width} × {height}",
                { Width: { } width } => $"up to {width} pixels wide",
                _ => $"up to {max.Height} pixels tall",
            };
    }

    public string Hint => Kind switch
    {
        DestinationKind.Everywhere => "Photos become JPG, videos MP4 and sound MP3. Word and PowerPoint files become PDFs, and ebooks and Markdown become web pages. PDFs and spreadsheets stay as they are.",
        DestinationKind.Social => PickedSite.Hint,
        DestinationKind.Email => "The size limit is for all files together. Many mail services stop at 20 to 25 MB, and sending adds about a third."
            + (_settings.EmailPhotos == EmailPhotos.Automatic ? " Automatic keeps JPG and PNG photos, and turns the rest into JPG." : "")
            + (!KeepsPhotoFormat && !KeepsVideoFormat ? "" : " Original keeps the format each file has, so not every device may open it."
                + (KeepsPhotoFormat ? " HEIC photos that have to change become JPG." : "")
                + (KeepsVideoFormat ? " Kinds of video the app can't save, such as AVI, become MP4 if they have to change." : "")),
        _ => (Combine ? "Photos and PDFs go into one PDF, in the order of the list. Other files are saved apart. "
                : PickedPdf is not null ? "Each photo becomes a PDF. To put them in one, tick Combine into One PDF. "
                : $"PDFs become {Format} pictures, one for each page. ")
            + (Combine ? "" : "The size limit is for each file. ")
            + "Word and PowerPoint files become PDFs."
            + (!PickedFormat.IsLossless() ? "" : $" {Format} keeps every detail, so quality doesn't change it and files are large.")
            + (PickedFormat == PhotoFormat.Avif ? " AVIF files are small, but take longer and don't open everywhere." : ""),
    };

    /// <summary>Sizes measured on a real 12 megapixel photo.</summary>
    public string QualityHint
    {
        get
        {
            var (text, size) = PickedQuality switch
            {
                PhotoQuality.Highest => ("Best for editing or printing large.", "7 MB"),
                PhotoQuality.High => ("Good for nearly everything.", "4 MB"),
                PhotoQuality.Medium => ("Saves space, and still looks good on a screen.", "2.3 MB"),
                _ => ("The smallest files. Fine details look softer.", "1.6 MB"),
            };
            if (PickedFormat == PhotoFormat.Jpeg)
                text += $" A 12 megapixel photo is about {size}.";
            if (VideosIgnoreQuality)
                text += PickedVideoFormat == VideoFormat.Gif ? " GIFs don't use this."
                    : PickedVideoRate is not null ? " Videos follow the bitrate instead."
                    : " WAV and FLAC keep every detail, so it doesn't change them.";
            // Otherwise a change here can seem to do nothing.
            return PickedQuality is PhotoQuality.High or PhotoQuality.Highest ? text + " Files that already work stay as they are." : text;
        }
    }

    public VideoFormat PickedVideoFormat =>
        AsksFormat ? _settings.FormatVideos
        : IsDiscord && _settings.DiscordGifs ? VideoFormat.Gif
        : VideoFormat.Mp4;

    public VideoEncoding? PickedEncoding => AsksAdvanced ? _settings.Encoding : null;
    public double? PickedFrameRate => AsksAdvanced ? _settings.FrameRate : null;
    public long? PickedVideoRate => AsksAdvanced && _settings.Megabits is { } megabits ? (long)(megabits * 1_000_000) : null;

    public long? LimitBytes => Kind switch
    {
        DestinationKind.Social => PickedChoice.LimitBytes,
        DestinationKind.Email => _settings.EmailLimitBytes,
        DestinationKind.FormatResize => _settings.ResizeLimitBytes,
        _ => null,
    };

    /// <summary>The choices of this destination, or of the picked site.</summary>
    private PictureChoices Picture =>
        _settings.Pictures.TryGetValue(PictureKey, out var picture) ? picture : _settings.Pictures[PictureKey] = new();
    private string PictureKey => AsksSite ? _settings.Site.ToString() : Kind.ToString();

    public PictureShape? PickedShape => !AsksPicture ? null : Shape switch
    {
        Recommended => PickedSite.Shape,
        Original => null,
        Custom => Picture is { RatioWidth: { } width, RatioHeight: { } height } ? PictureShape.Exactly(width, height) : null,
        FreeCrop => PictureShape.Free,
        var name => Ratios.Single(r => r.Name == name).Shape,
    };

    /// <summary>What files with another shape get. Someone who picks a shape wants it, but a site's own is only advice.</summary>
    public ShapeFix PickedFix => Shape == FreeCrop ? ShapeFix.Crop : Picture.Fix ?? (Shape == Recommended ? ShapeFix.LeaveAsIs : ShapeFix.Crop);

    /// <summary>Says in the list why a file is asking for a choice.</summary>
    public string FixNote(bool isCutOff, PictureShape? best) =>
        Shape == FreeCrop ? "Keep any part of this."
        : Shape != Recommended ? "This has another aspect ratio."
        : isCutOff ? $"{PickedSite.Kind} would crop this."
        : NameOf(best) is { } name ? $"{name} fills the most of the screen."
        : "";

    private static string? NameOf(PictureShape? shape) => Ratios.FirstOrDefault(r => r.Shape == shape).Name;

    public PictureLimit? PickedResolution => !AsksPicture || Resolution is Original or Recommended ? null
        : Resolution != Custom ? new(ShortSide: Resolutions.Single(r => r.Name == Resolution).ShortSide)
        : (Picture.Width ?? Picture.Height) is null ? null
        : new(Picture.Width, Picture.Height);

    public PhotoFormat PickedFormat => PickedPdf is not null ? PhotoFormat.Jpeg : AsksFormat ? _settings.Format : IsDiscord ? _settings.DiscordPhotos ?? PhotoFormat.Jpeg : PhotoFormat.Jpeg;

    public PhotoQuality PickedQuality => Kind switch
    {
        DestinationKind.Everywhere => _settings.EverywhereQuality,
        DestinationKind.Social => _settings.SiteQualities.GetValueOrDefault(_settings.Site, PhotoQuality.High),
        DestinationKind.FormatResize => _settings.FormatQuality,
        _ => PhotoQuality.High,
    };

    private SocialSite PickedSite => SocialSite.Get(_settings.Site);

    private SiteChoice PickedChoice =>
        PickedSite.Choices.FirstOrDefault(c => c.Name == _settings.SiteChoices.GetValueOrDefault(_settings.Site))
        ?? PickedSite.Choices[0];

    public BorderColor PickedBorder => _settings.Border;

    public IReadOnlyList<string> SiteNames { get; } = [.. SocialSite.All.Select(s => s.Name)];
    public string? ChoiceTitle => PickedSite.ChoiceTitle;
    public IReadOnlyList<string> ChoiceNames => SiteChoiceNames[_settings.Site];
    public IReadOnlyList<string> ShapeNames => AsksSite && PickedSite.ShapeHint is not null ? SiteRatioNames : RatioNames;
    public IReadOnlyList<string> FixNames => FileItem.AllFixNames;
    public IReadOnlyList<string> ResolutionNames =>
        AsksSite && (PickedSite.BestPhoto ?? PickedSite.BestVideo) is not null ? BestResolutionNames : AllResolutionNames;
    public IReadOnlyList<string> BorderNames { get; } = Enum.GetNames<BorderColor>();
    public IReadOnlyList<string> QualityNames { get; } = [.. Qualities.Select(q => q.Name)];
    public IReadOnlyList<string> FormatNames => IsDiscord ? DiscordFormatNames : IsEmail ? EmailFormatNames : AllFormatNames;
    public IReadOnlyList<string> EncodingNames => EncodingsFor[PickedVideoFormat];
    public IReadOnlyList<string> FrameRateNames { get; } = [Original, .. FrameRates.Select(f => f.ToString())];
    public IReadOnlyList<string> VideoKindNames => IsEmail ? EmailVideoNames : _videoKindNames ??=
        [.. VideoKinds.Where(v => AsksFormat || v.Format is VideoFormat.Mp4 or VideoFormat.Gif).Select(v => v.Name)];
    public IReadOnlyList<string> SizeUnits { get; } = ["MB", "KB"];
    public string SizeTitle => AsksFormat ? "Size Limit (Optional)" : "Size Limit";
    public string? SizePlaceholder => AsksFormat ? "None" : null;

    public string Site
    {
        get => PickedSite.Name;
        set => Choose(value, Site, () => 
        {
            _settings.Site = SocialSite.All.Single(s => s.Name == value).Kind;
            ShowSavedSize(); // Typed numbers belong to a site too.
        });
    }

    /// <summary>The picked option of the setting only this site has, such as the Discord plan.</summary>
    public string Choice
    {
        get => PickedChoice.Name;
        set
        {
            // The list can still report another site's option while it changes over.
            if (PickedSite.Choices.Any(c => c.Name == value))
                Choose(value, Choice, () => _settings.SiteChoices[_settings.Site] = value);
        }
    }

    /// <summary>The picked aspect ratio. Files with another one get a notice in the list.</summary>
    public string Shape
    {
        get => ShapeNames.Contains(Picture.Ratio) ? Picture.Ratio! : ShapeNames[0];
        set
        {
            if (ShapeNames.Contains(value))
                Choose(value, Shape, () => Picture.Ratio = value);
        }
    }

    public string Fix
    {
        get => FileItem.NameOf(PickedFix);
        set => Choose(value, Fix, () => Picture.Fix = FileItem.FixNamed(value));
    }

    public string Resolution
    {
        get => ResolutionNames.Contains(Picture.Resolution) ? Picture.Resolution! : ResolutionNames[0];
        set
        {
            if (ResolutionNames.Contains(value))
                Choose(value, Resolution, () => Picture.Resolution = value);
        }
    }

    public string ShapeHint => Shape == Recommended
        ? BestShapeHint + PickedSite.ShapeHint + " Nothing is cropped unless you choose it here or in the list."
        : "You can also choose this for each file in the list.";

    private string BestShapeHint => (NameOf(PickedSite.BestPhotoShape), NameOf(PickedSite.BestVideoShape)) switch
    {
        ({ } photo, { } video) when photo == video => $"{photo} fills the most of the screen there. ",
        ({ } photo, { } video) => $"{photo} photos and {video} videos fill the most of the screen there. ",
        ({ } photo, null) => $"{photo} photos fill the most of the screen there. ",
        _ => "",
    };

    public string ResolutionHint => Resolution switch
    {
        Original => "",
        Recommended => BestHint,
        Custom => "Leave one empty for any size. ",
        _ => $"The shorter side is at most {PickedResolution!.ShortSide} pixels. ",
    } + "Nothing is enlarged." + (PickedVideoFormat == VideoFormat.Gif ? " GIFs are at most 640 pixels wide or tall." : "");

    public string Border
    {
        get => _settings.Border.ToString();
        set => Choose(value, Border, () => _settings.Border = Enum.Parse<BorderColor>(value));
    }

    public string Quality
    {
        get => Qualities.Single(q => q.Quality == PickedQuality).Name;
        set => Choose(value, Quality, () =>
        {
            var quality = Qualities.Single(q => q.Name == value).Quality;
            if (Kind == DestinationKind.Everywhere)
                _settings.EverywhereQuality = quality;
            else if (AsksSite)
                _settings.SiteQualities[_settings.Site] = quality;
            else
                _settings.FormatQuality = quality;
        });
    }

    public bool Zip
    {
        get => AsksZip && _settings.ZipEmails;
        set
        {
            if (!AsksZip || value == _settings.ZipEmails)
                return;
            _settings.ZipEmails = value;
            SaveChoice();
        }
    }

    /// <summary>Whether all photos and PDFs go into one PDF.</summary>
    public bool Combine
    {
        get => AsksCombine && _settings.CombinePdf;
        set
        {
            if (!AsksCombine || value == _settings.CombinePdf)
                return;
            _settings.CombinePdf = value;
            SaveChoice();
        }
    }

    public IReadOnlyList<string> PaperNames { get; } = [.. Papers.Select(p => p.Name)];

    public string Paper
    {
        get => Papers.Single(p => p.Paper == _settings.Paper).Name;
        set => Choose(value, Paper, () => _settings.Paper = Papers.Single(p => p.Name == value).Paper);
    }

    public string PaperHint => _settings.Paper == PaperSize.FitPhoto
        ? "Each page is exactly the photo. Pages that already are in a PDF keep their size."
        : "Photos go in the middle of a page with half an inch around them, ready to print. Pages that already are in a PDF keep their size.";

    public string VideoKind
    {
        get => KeepsVideoFormat ? Original : VideoKinds.Single(v => v.Format == PickedVideoFormat).Name;
        set => Choose(value, VideoKind, () =>
        {
            if (IsEmail)
            {
                _settings.EmailKeepsVideos = value == Original;
                return;
            }
            var format = VideoKinds.Single(v => v.Name == value).Format;
            if (AsksSite)
                _settings.DiscordGifs = format == VideoFormat.Gif;
            else
                _settings.FormatVideos = format;
        });
    }

    public VideoFormat PickedSoundFormat => AsksFormat ? _settings.FormatSound : VideoFormat.Mp3;
    public IReadOnlyList<string> SoundKindNames { get; } = [.. SoundKinds.Select(s => s.Name)];

    public string SoundKind
    {
        get => SoundKinds.Single(s => s.Format == PickedSoundFormat).Name;
        set => Choose(value, SoundKind, () => _settings.FormatSound = SoundKinds.Single(s => s.Name == value).Format);
    }

    public SheetFormat PickedSheetFormat => _settings.FormatSheets;
    public IReadOnlyList<string> SheetKindNames { get; } = [.. SheetKinds.Select(s => s.Name)];

    public string SheetKind
    {
        get => SheetKinds.Single(s => s.Format == PickedSheetFormat).Name;
        set => Choose(value, SheetKind, () => _settings.FormatSheets = SheetKinds.Single(s => s.Name == value).Format);
    }

    public TextFormat PickedTextFormat => _settings.FormatText;
    public IReadOnlyList<string> TextKindNames { get; } = [.. TextKinds.Select(s => s.Name)];

    public string TextKind
    {
        get => TextKinds.Single(s => s.Format == PickedTextFormat).Name;
        set => Choose(value, TextKind, () => _settings.FormatText = TextKinds.Single(s => s.Name == value).Format);
    }

    public string Format
    {
        get => IsEmail ? EmailFormats.Single(f => f.Photos == _settings.EmailPhotos).Name : PicksFormat ? Automatic : PickedPdf is not null ? Pdf : Formats.Single(f => f.Format == PickedFormat).Name;
        set
        {
            if (!FormatNames.Contains(value))
                return;
            Choose(value, Format, () =>
            {
                if (IsEmail)
                    _settings.EmailPhotos = EmailFormats.Single(f => f.Name == value).Photos;
                else if (IsDiscord)
                    _settings.DiscordPhotos = value == Automatic ? null : Formats.Single(f => f.Name == value).Format;
                else if (value == Pdf)
                    _settings.PhotosAsPdf = true;
                else
                {
                    // One PDF can't hold other formats, so picking one ends that too.
                    (_settings.PhotosAsPdf, _settings.CombinePdf) = (false, false);
                    _settings.Format = Formats.Single(f => f.Name == value).Format;
                }
            });
        }
    }

    private string BestHint
    {
        get
        {
            var video = PickedSite.BestVideo;
            var photo = PickedSite.For(PickedChoice).MaxPicture == PickedChoice.MaxPicture ? null : PickedSite.BestPhoto; // Telegram sends files as they are.
            static string Side(PictureLimit limit) => limit.ShortSide is { } side ? $"{side}p" : $"{limit.LongSide} pixels";
            return photo == video ? photo is null ? "" : $"{Side(photo)}, the size this site uses. "
                : (photo is null ? "" : $"{Side(photo)} for photos, the size this site uses. ")
                    + (video is null ? "" : $"{Side(video)} for videos, the size this site uses. ");
        }
    }

    public string Encoding
    {
        get => Encodings.Single(e => e.Encoding == (VideoEncodings.For(PickedVideoFormat) is { Count: > 0 } possible
            ? possible.FirstOrDefault(p => p == _settings.Encoding, possible[0]) : VideoEncoding.H264)).Name;
        set
        {
            // The list can still report another format's option while it changes over.
            if (EncodingNames.Contains(value))
                Choose(value, Encoding, () => _settings.Encoding = Encodings.Single(e => e.Name == value).Encoding);
        }
    }

    public string EncodingHint => Encoding switch
    {
        "H.265" => "Smaller files at the same quality. It takes longer, and some older devices and browsers can't play it.",
        "AV1" => "The smallest files. It can take many times longer, and older devices can't play it.",
        "VP9" => "The usual choice for WebM. Browsers play it, but it takes longer to make than an MP4.",
        _ => "Plays on nearly everything.",
    };

    public string FrameRate
    {
        get => _settings.FrameRate?.ToString() ?? Original;
        set => Choose(value, FrameRate, () => _settings.FrameRate = value == Original ? null : int.Parse(value));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MegabitsProblem))]
    public partial string MegabitsText { get; set; } = "";

    public bool MegabitsProblem => !string.IsNullOrWhiteSpace(MegabitsText) && Sizes.ParseMegabits(MegabitsText) is null;

    partial void OnMegabitsTextChanged(string value)
    {
        if (_showing || MegabitsProblem || Sizes.ParseMegabits(value) == _settings.Megabits)
            return;
        _settings.Megabits = Sizes.ParseMegabits(value);
        SaveChoice();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeProblem))]
    public partial string SizeText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeProblem))]
    public partial string SizeUnit { get; set; } = "MB";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RatioProblem))]
    public partial string RatioWidthText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RatioProblem))]
    public partial string RatioHeightText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PixelProblem))]
    public partial string WidthText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PixelProblem))]
    public partial string HeightText { get; set; } = "";

    public bool SizeProblem => AsksSize && !IsLeftOut(SizeText) && Sizes.Parse(SizeText, SizeUnit) is null;
    public bool PixelProblem => AsksPixels && (IsWrong(WidthText) || IsWrong(HeightText));

    public bool RatioProblem => AsksRatio && new[] { RatioWidthText, RatioHeightText }
        .Any(t => !string.IsNullOrWhiteSpace(t) && Sizes.ParseRatioPart(t) is null);

    // Only "Format/Resize" works without a limit.
    private bool IsLeftOut(string? text) => AsksFormat && string.IsNullOrWhiteSpace(text);
    private static bool IsWrong(string? text) => !string.IsNullOrWhiteSpace(text) && Sizes.ParsePixels(text) is null;

    partial void OnSizeTextChanged(string value) => SizeTyped();
    partial void OnSizeUnitChanged(string value) => SizeTyped();
    partial void OnWidthTextChanged(string value) => PixelsTyped();
    partial void OnHeightTextChanged(string value) => PixelsTyped();
    partial void OnRatioWidthTextChanged(string value) => RatioTyped();
    partial void OnRatioHeightTextChanged(string value) => RatioTyped();

    /// <summary>Shows the sizes in use, for when the panel opens after something unreadable was typed.</summary>
    public void ShowSavedSize()
    {
        // Everything changes before anything is read, so a half-changed size is never saved.
        _showing = true;
        if (LimitBytes is { } bytes)
        {
            SizeUnit = bytes >= Core.Destination.Megabyte ? "MB" : "KB";
            SizeText = (bytes / (SizeUnit == "MB" ? 1_000_000.0 : 1_000.0)).ToString("0.######");
        }
        else
        {
            SizeText = "";
        }
        WidthText = Picture.Width?.ToString() ?? "";
        HeightText = Picture.Height?.ToString() ?? "";
        MegabitsText = _settings.Megabits?.ToString() ?? "";
        RatioWidthText = Picture.RatioWidth?.ToString() ?? "";
        RatioHeightText = Picture.RatioHeight?.ToString() ?? "";
        _showing = false;
    }

    private void SizeTyped()
    {
        if (_showing || !AsksSize || SizeProblem)
            return;
        var bytes = Sizes.Parse(SizeText, SizeUnit);
        if (bytes == LimitBytes)
            return;
        if (AsksFormat)
            _settings.ResizeLimitBytes = bytes;
        else if (bytes is { } limit)
            _settings.EmailLimitBytes = limit;
        SaveChoice();
    }

    private void PixelsTyped()
    {
        if (_showing || !AsksPixels || PixelProblem)
            return;
        var (width, height) = (Sizes.ParsePixels(WidthText), Sizes.ParsePixels(HeightText));
        if ((width, height) == (Picture.Width, Picture.Height))
            return;
        (Picture.Width, Picture.Height) = (width, height);
        SaveChoice();
    }

    private void RatioTyped()
    {
        if (_showing || !AsksRatio || RatioProblem)
            return;
        var (width, height) = (Sizes.ParseRatioPart(RatioWidthText), Sizes.ParseRatioPart(RatioHeightText));
        if ((width, height) == (Picture.RatioWidth, Picture.RatioHeight))
            return;
        (Picture.RatioWidth, Picture.RatioHeight) = (width, height);
        SaveChoice();
    }

    // A list briefly reports null while it's being built or closed.
    private void Choose(string? value, string current, Action set)
    {
        if (value is null || value == current)
            return;
        set();
        SaveChoice();
    }

    private void SaveChoice()
    {
        _settings.Save();
        OnPropertyChanged(""); // Nearly everything on the card depends on the choices.
        _changed(this);
    }
}
