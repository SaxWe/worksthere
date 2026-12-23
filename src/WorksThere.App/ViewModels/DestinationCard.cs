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
    ];

    // Made once, because a list that is replaced while in use loses what was picked.
    private static readonly Dictionary<SocialSiteKind, string[]> SiteChoiceNames =
        SocialSite.All.ToDictionary(s => s.Kind, s => s.Choices.Select(c => c.Name).ToArray());

    private static readonly (VideoFormat Format, string Name)[] VideoKinds =
    [
        (VideoFormat.Mp4, "MP4 Video"),
        (VideoFormat.Gif, "GIF Without Sound"),
        (VideoFormat.Mp3, "MP3 Sound Only"),
    ];

    private const string Recommended = "Recommended";
    private const string Original = "Original";
    private const string Custom = "Custom";

    private static readonly (string Name, PictureShape Shape)[] Ratios =
    [
        ("1:1", PictureShape.Exactly(1, 1)),
        ("4:5", PictureShape.Exactly(4, 5)),
        ("3:4", PictureShape.Exactly(3, 4)),
        ("9:16", PictureShape.Exactly(9, 16)),
        ("16:9", PictureShape.Exactly(16, 9)),
    ];

    private static readonly string[] RatioNames = [Original, .. Ratios.Select(r => r.Name), Custom];
    private static readonly string[] SiteRatioNames = [Recommended, .. RatioNames];

    // The number in names such as 1080p is the shorter side, so it also fits upright pictures.
    private static readonly (string Name, uint ShortSide)[] Resolutions =
        [("4K", 2160), ("1440p", 1440), ("1080p", 1080), ("720p", 720), ("480p", 480)];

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
    public Destination Destination => (AsksSite ? PickedSite.For(PickedChoice) : _destination) with { Shape = PickedShape };
    public DestinationKind Kind => _destination.Kind;
    public string Title => _destination.Title;
    public string SettingsName => (AsksSite ? PickedSite.Name : Title) + " Settings";

    /// <summary>Names the destination above a preview.</summary>
    public string PreviewText => (AsksSite ? PickedSite.Name : Title) + ". Nothing is saved yet.";

    public bool AsksSite => Kind == DestinationKind.Social;
    public bool AsksChoice => AsksSite && PickedSite.ChoiceTitle is not null;
    public bool AsksZip => Kind == DestinationKind.Email;

    /// <summary>Whether the aspect ratio and resolution can be picked. An email's limit decides them, and stickers have their own.</summary>
    public bool AsksPicture => Kind != DestinationKind.Email && !(AsksSite && PickedChoice.IsSticker);
    public bool AsksRatio => AsksPicture && Shape == Custom;
    public bool AsksFix => AsksPicture && PickedShape is not null;
    public bool AsksPixels => AsksPicture && Resolution == Custom;
    public bool AsksSize => Kind == DestinationKind.Email || AsksFormat;
    public bool AsksFormat => Kind == DestinationKind.FormatResize;
    public bool AsksVideoKind => AsksFormat || (AsksSite && _settings.Site == SocialSiteKind.Discord);
    public bool AsksQuality => Kind == DestinationKind.Everywhere || (AsksSite && !PickedChoice.IsSticker) || (AsksFormat && (PickedFormat != PhotoFormat.Png || PickedVideoFormat != VideoFormat.Gif));

    /// <summary>What the person gets with the current choices.</summary>
    public string Description => string.Join(", ", [MainDescription, .. AsksPicture ? PictureParts() : []]);

    private string MainDescription => Kind switch
    {
        DestinationKind.Social when LimitBytes is { } limit => (PickedChoice.IsSticker ? "Stickers under " : "Under ") + Sizes.Describe(limit) + " each",
        DestinationKind.Everywhere => "JPG or MP4, for almost any device",
        DestinationKind.Social => $"{Quality} quality JPG or MP4",
        DestinationKind.Email => $"Under {Sizes.Describe(LimitBytes!.Value)} altogether",
        _ => string.Join(", ", FormatParts()),
    };

    private IEnumerable<string> FormatParts()
    {
        yield return Format;
        if (PickedFormat != PhotoFormat.Png)
            yield return Quality.ToLowerInvariant() + " quality";
        if (LimitBytes is { } limit)
            yield return $"under {Sizes.Describe(limit)} each";
    }

    private IEnumerable<string> PictureParts()
    {
        if (PickedShape is not null && Shape != Recommended)
            yield return Shape == Custom ? $"{Picture.RatioWidth}:{Picture.RatioHeight}" : Shape;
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
        DestinationKind.Everywhere => "Photos become JPG and videos become MP4.",
        DestinationKind.Social => PickedSite.Hint,
        DestinationKind.Email => "For all files together. Many mail services stop at 20 to 25 MB, and sending adds about a third.",
        _ => "The size limit is for each file."
            + (PickedFormat != PhotoFormat.Png ? "" : " PNG keeps every detail, so quality doesn't change it and files are large."),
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
            if (PickedVideoFormat == VideoFormat.Gif)
                text += " GIFs don't use this.";
            // Otherwise a change here can seem to do nothing.
            return PickedQuality is PhotoQuality.High or PhotoQuality.Highest ? text + " Files that already work stay as they are." : text;
        }
    }

    public VideoFormat PickedVideoFormat =>
        AsksFormat ? _settings.FormatVideos
        : AsksVideoKind && _settings.DiscordGifs ? VideoFormat.Gif
        : VideoFormat.Mp4;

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
        var name => Ratios.Single(r => r.Name == name).Shape,
    };

    /// <summary>What files with another shape get. Someone who picks a shape wants it, but a site's own is only advice.</summary>
    public ShapeFix PickedFix => Picture.Fix ?? (Shape == Recommended ? ShapeFix.LeaveAsIs : ShapeFix.Crop);

    /// <summary>Says in the list why a file is asking for a choice.</summary>
    public string FixNote => Shape == Recommended ? "The site would cut this off." : "This has another aspect ratio.";

    public PictureLimit? PickedResolution => !AsksPicture || Resolution == Original ? null
        : Resolution != Custom ? new(ShortSide: Resolutions.Single(r => r.Name == Resolution).ShortSide)
        : (Picture.Width ?? Picture.Height) is null ? null
        : new(Picture.Width, Picture.Height);

    public PhotoFormat PickedFormat => AsksFormat ? _settings.Format : PhotoFormat.Jpeg;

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
    public IReadOnlyList<string> ShapeNames => AsksSite && PickedSite.Shape is not null ? SiteRatioNames : RatioNames;
    public IReadOnlyList<string> FixNames => FileItem.AllFixNames;
    public IReadOnlyList<string> ResolutionNames { get; } = [Original, .. Resolutions.Select(r => r.Name), Custom];
    public IReadOnlyList<string> BorderNames { get; } = Enum.GetNames<BorderColor>();
    public IReadOnlyList<string> QualityNames { get; } = [.. Qualities.Select(q => q.Name)];
    public IReadOnlyList<string> FormatNames { get; } = [.. Formats.Select(f => f.Name)];
    public IReadOnlyList<string> VideoKindNames => _videoKindNames ??=
        [.. VideoKinds.Where(v => AsksFormat || v.Format != VideoFormat.Mp3).Select(v => v.Name)];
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
        get => ResolutionNames.Contains(Picture.Resolution) ? Picture.Resolution! : Original;
        set => Choose(value, Resolution, () => Picture.Resolution = value);
    }

    public string ShapeHint => Shape == Recommended
        ? $"Photos from 3:4 to {(PickedSite.Shape!.Widest == 2 ? "2:1" : PickedSite.Shape.Widest + ":1")} show in full there. Others get a choice in the list."
        : "You can also choose this for each file in the list.";

    public string ResolutionHint => Resolution switch
    {
        Original => "",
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

    public string VideoKind
    {
        get => VideoKinds.Single(v => v.Format == PickedVideoFormat).Name;
        set => Choose(value, VideoKind, () =>
        {
            var format = VideoKinds.Single(v => v.Name == value).Format;
            if (AsksSite)
                _settings.DiscordGifs = format == VideoFormat.Gif;
            else
                _settings.FormatVideos = format;
        });
    }

    public string Format
    {
        get => Formats.Single(f => f.Format == PickedFormat).Name;
        set => Choose(value, Format, () => _settings.Format = Formats.Single(f => f.Name == value).Format);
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
