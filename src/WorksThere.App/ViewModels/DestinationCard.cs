using CommunityToolkit.Mvvm.ComponentModel;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>One card under "Where Are They Going?", with the choices behind its cog.</summary>
public sealed partial class DestinationCard : ObservableObject
{
    private static readonly (DiscordPlan Plan, string Name, long Limit)[] Plans =
    [
        // Slightly under Discord's 20 MB, 50 MB and 1 GB, so nothing lands right on the edge.
        (DiscordPlan.Free, "Free (20 MB)", 19 * Destination.Megabyte),
        (DiscordPlan.NitroBasic, "Nitro Basic (50 MB)", 49 * Destination.Megabyte),
        (DiscordPlan.Nitro, "Nitro (1 GB)", 990 * Destination.Megabyte),
    ];

    private static readonly (PhotoQuality Quality, string Name)[] Qualities =
    [
        (PhotoQuality.Highest, "Highest"),
        (PhotoQuality.High, "High"),
        (PhotoQuality.Smaller, "Smaller File"),
    ];

    private static readonly (PhotoFormat Format, string Name)[] Formats =
    [
        (PhotoFormat.Jpeg, "JPG"),
        (PhotoFormat.Png, "PNG"),
        (PhotoFormat.WebP, "WebP"),
    ];

    private readonly AppSettings _settings;
    private readonly Action<DestinationCard> _changed;

    public DestinationCard(Destination destination, AppSettings settings, Action<DestinationCard> changed)
    {
        Destination = destination;
        _settings = settings;
        _changed = changed;
        ShowSavedSize();
    }

    public Destination Destination { get; }
    public DestinationKind Kind => Destination.Kind;
    public string Title => Destination.Title;
    public string SettingsName => Title + " Settings";

    public bool AsksPlan => Kind == DestinationKind.Discord;
    public bool AsksSize => Kind is DestinationKind.Email or DestinationKind.Form;
    public bool AsksFormat => Kind == DestinationKind.SpecificFormat;
    public bool AsksQuality => Kind == DestinationKind.AnyPc || (AsksFormat && PickedFormat != PhotoFormat.Png);

    /// <summary>What the person gets with the current choices.</summary>
    public string Description => Kind switch
    {
        DestinationKind.AnyPc => Quality switch
        {
            "Highest" => "Highest quality JPG",
            "High" => "High quality JPG",
            _ => "Smaller JPG",
        },
        DestinationKind.Discord => $"Under {Sizes.Describe(LimitBytes!.Value)} each",
        DestinationKind.Email => $"Under {Sizes.Describe(LimitBytes!.Value)} altogether",
        DestinationKind.Form => $"JPG under {Sizes.Describe(LimitBytes!.Value)} each",
        _ => AsksQuality ? $"{Format}, {Quality.ToLowerInvariant().Replace(" file", "")} quality" : Format,
    };

    public string Hint => Kind switch
    {
        DestinationKind.AnyPc => "Higher quality makes larger files.",
        DestinationKind.Discord => "Photos stay a little under your plan's limit.",
        DestinationKind.Email => "For all photos together. Many mail services stop at 20 to 25 MB, and sending adds about a third.",
        DestinationKind.Form => "For each photo. Use the size the form asks for.",
        _ => AsksQuality ? "Higher quality makes larger files." : "PNG keeps every detail, so files are large.",
    };

    public long? LimitBytes => Kind switch
    {
        DestinationKind.Discord => Plans.Single(p => p.Plan == _settings.DiscordPlan).Limit,
        DestinationKind.Email => _settings.EmailLimitBytes,
        DestinationKind.Form => _settings.FormLimitBytes,
        _ => null,
    };

    public PhotoFormat PickedFormat => AsksFormat ? _settings.Format : PhotoFormat.Jpeg;

    public PhotoQuality PickedQuality => Kind switch
    {
        DestinationKind.AnyPc => _settings.AnyPcQuality,
        DestinationKind.SpecificFormat => _settings.FormatQuality,
        _ => PhotoQuality.High,
    };

    public IReadOnlyList<string> PlanNames { get; } = [.. Plans.Select(p => p.Name)];
    public IReadOnlyList<string> QualityNames { get; } = [.. Qualities.Select(q => q.Name)];
    public IReadOnlyList<string> FormatNames { get; } = [.. Formats.Select(f => f.Name)];
    public IReadOnlyList<string> SizeUnits { get; } = ["MB", "KB"];

    public string Plan
    {
        get => Plans.Single(p => p.Plan == _settings.DiscordPlan).Name;
        set => Choose(value, Plan, () => _settings.DiscordPlan = Plans.Single(p => p.Name == value).Plan);
    }

    public string Quality
    {
        get => Qualities.Single(q => q.Quality == PickedQuality).Name;
        set => Choose(value, Quality, () =>
        {
            var quality = Qualities.Single(q => q.Name == value).Quality;
            if (Kind == DestinationKind.AnyPc)
                _settings.AnyPcQuality = quality;
            else
                _settings.FormatQuality = quality;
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

    public bool SizeProblem => AsksSize && Sizes.Parse(SizeText, SizeUnit) is null;

    partial void OnSizeTextChanged(string value) => SizeTyped();
    partial void OnSizeUnitChanged(string value) => SizeTyped();

    /// <summary>Shows the size in use, for when the panel opens after something unreadable was typed.</summary>
    public void ShowSavedSize()
    {
        if (!AsksSize)
            return;
        var bytes = LimitBytes!.Value;
        var unit = bytes >= Destination.Megabyte ? "MB" : "KB";
        // Both change before either is read, so a half-changed size is never saved.
        _showing = true;
        SizeUnit = unit;
        SizeText = (bytes / (unit == "MB" ? 1_000_000.0 : 1_000.0)).ToString("0.######");
        _showing = false;
    }

    private bool _showing;

    private void SizeTyped()
    {
        if (_showing || !AsksSize || Sizes.Parse(SizeText, SizeUnit) is not { } bytes || bytes == LimitBytes)
            return;
        if (Kind == DestinationKind.Email)
            _settings.EmailLimitBytes = bytes;
        else
            _settings.FormLimitBytes = bytes;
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
        foreach (var name in (string[])[nameof(Plan), nameof(Quality), nameof(Format), nameof(AsksQuality), nameof(Description), nameof(Hint)])
            OnPropertyChanged(name);
        _changed(this);
    }
}
