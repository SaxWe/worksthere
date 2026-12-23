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

    private static readonly Dictionary<SocialSiteKind, string[]> SiteShapeNames =
        SocialSite.All.ToDictionary(s => s.Kind, s => (s.Shapes ?? []).Select(c => c.Name).ToArray());

    private readonly Destination _destination;
    private readonly AppSettings _settings;
    private readonly Action<DestinationCard, bool> _changed;
    private bool _showing;
    private string[]? _videoKindNames;

    /// <param name="changed">Called after a choice, with true when it means the files are going here.</param>
    public DestinationCard(Destination destination, AppSettings settings, Action<DestinationCard, bool> changed)
    {
        _destination = destination;
        _settings = settings;
        _changed = changed;
        ShowSavedSize();
    }

    /// <summary>What works there with the current choices, except typed sizes.</summary>
    public Destination Destination => AsksSite ? PickedSite.For(PickedChoice, PickedShape?.Shape) : _destination;
    public DestinationKind Kind => _destination.Kind;
    public string Title => _destination.Title;
    public string SettingsName => (AsksSite ? PickedSite.Name : Title) + " Settings";

    /// <summary>Names the destination above a preview.</summary>
    public string PreviewText => (AsksSite ? PickedSite.Name : Title) + ". Nothing is saved yet.";

    public bool AsksSite => Kind == DestinationKind.Social;
    public bool AsksChoice => AsksSite && PickedSite.ChoiceTitle is not null;
    public bool AsksZip => Kind == DestinationKind.Email;
    public bool AsksShape => AsksSite && PickedSite.Shapes is not null;
    public bool AsksSize => Kind == DestinationKind.Email || AsksFormat;
    public bool AsksPixels => AsksFormat;
    public bool AsksFormat => Kind == DestinationKind.FormatResize;
    public bool AsksVideoKind => AsksFormat || (AsksSite && _settings.Site == SocialSiteKind.Discord);
    public bool AsksQuality => Kind == DestinationKind.Everywhere || (AsksSite && !PickedChoice.IsSticker) || (AsksFormat && PickedFormat != PhotoFormat.Png);

    /// <summary>What the person gets with the current choices.</summary>
    public string Description => Kind switch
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
        if (AsksQuality)
            yield return Quality.ToLowerInvariant() + " quality";
        if (LimitBytes is { } limit)
            yield return $"under {Sizes.Describe(limit)} each";
        if (MaxPicture is { } max)
            yield return max switch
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
        _ => "Sizes are for each file. Everything keeps its shape and is never enlarged."
            + (AsksQuality ? "" : " PNG keeps every detail, so files are large."),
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
            return PickedFormat == PhotoFormat.Jpeg ? $"{text} A 12 megapixel photo is about {size}." : text;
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

    public PictureLimit? MaxPicture => Kind switch
    {
        DestinationKind.Social => PickedChoice.MaxPicture,
        DestinationKind.FormatResize when (_settings.ResizeWidth ?? _settings.ResizeHeight) is not null =>
            new(_settings.ResizeWidth, _settings.ResizeHeight),
        _ => null,
    };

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

    private ShapeChoice? PickedShape =>
        PickedSite.Shapes?.FirstOrDefault(c => c.Name == _settings.SiteShapes.GetValueOrDefault(_settings.Site))
        ?? PickedSite.Shapes?[0];

    public BorderColor PickedBorder => _settings.Border;

    public IReadOnlyList<string> SiteNames { get; } = [.. SocialSite.All.Select(s => s.Name)];
    public string? ChoiceTitle => PickedSite.ChoiceTitle;
    public IReadOnlyList<string> ChoiceNames => SiteChoiceNames[_settings.Site];
    public IReadOnlyList<string> ShapeNames => SiteShapeNames[_settings.Site];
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
        set => Choose(value, Site, () => _settings.Site = SocialSite.All.Single(s => s.Name == value).Kind, selects: true);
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

    /// <summary>The tallest photo the site should get. Taller ones get a notice in the list.</summary>
    public string? Shape
    {
        get => PickedShape?.Name;
        set
        {
            if (PickedSite.Shapes?.Any(c => c.Name == value) == true)
                Choose(value, Shape!, () => _settings.SiteShapes[_settings.Site] = value!);
        }
    }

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
            SaveChoice(selects: true);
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
    [NotifyPropertyChangedFor(nameof(PixelProblem))]
    public partial string WidthText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PixelProblem))]
    public partial string HeightText { get; set; } = "";

    public bool SizeProblem => AsksSize && !IsLeftOut(SizeText) && Sizes.Parse(SizeText, SizeUnit) is null;
    public bool PixelProblem => AsksPixels && (IsWrong(WidthText) || IsWrong(HeightText));

    // Only "Format/Resize" works without a limit.
    private bool IsLeftOut(string? text) => AsksFormat && string.IsNullOrWhiteSpace(text);
    private bool IsWrong(string? text) => !IsLeftOut(text) && Sizes.ParsePixels(text) is null;

    partial void OnSizeTextChanged(string value) => SizeTyped();
    partial void OnSizeUnitChanged(string value) => SizeTyped();
    partial void OnWidthTextChanged(string value) => PixelsTyped();
    partial void OnHeightTextChanged(string value) => PixelsTyped();

    /// <summary>Shows the sizes in use, for when the panel opens after something unreadable was typed.</summary>
    public void ShowSavedSize()
    {
        if (!AsksSize)
            return;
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
        WidthText = MaxPicture?.Width?.ToString() ?? "";
        HeightText = MaxPicture?.Height?.ToString() ?? "";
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
        if ((width, height) == (_settings.ResizeWidth, _settings.ResizeHeight))
            return;
        (_settings.ResizeWidth, _settings.ResizeHeight) = (width, height);
        SaveChoice();
    }

    // A list briefly reports null while it's being built or closed.
    private void Choose(string? value, string current, Action set, bool selects = false)
    {
        if (value is null || value == current)
            return;
        set();
        SaveChoice(selects);
    }

    private void SaveChoice(bool selects = false)
    {
        _settings.Save();
        OnPropertyChanged(""); // Nearly everything on the card depends on the choices.
        _changed(this, selects);
    }
}
