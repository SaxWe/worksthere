using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorksThere.App.Theme;

namespace WorksThere.App.ViewModels;

/// <summary>What Windows itself uses.</summary>
public sealed record WindowsLook(bool IsDark, Color Accent)
{
    public static WindowsLook Usual { get; } = new(false, Color.Parse("#0078D4"));
}

/// <summary>The Appearance page: themes, and the mode and color of the Standard one.</summary>
public sealed partial class AppearanceViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private WindowsLook _windows = WindowsLook.Usual;

    public AppearanceViewModel(AppSettings settings)
    {
        _settings = settings;
        Themes = [.. Enum.GetValues<ThemeKind>().Select(k => new ThemeChoice(k, this))];
        Modes =
        [
            new(ThemeMode.MatchWindows, "Match Windows", "Follows your PC's setting", this),
            new(ThemeMode.Light, "Light", null, this),
            new(ThemeMode.Dark, "Dark", "Soft dark gray", this),
            new(ThemeMode.Black, "Black", "True black, for OLED screens", this),
        ];
        ThemeColors = [.. Enum.GetValues<ThemeColor>().Select(c => new ColorChoice(c, c == ThemeColor.MatchWindows ? "Match Windows" : c.ToString(), this))];
        Refresh();
    }

    /// <summary>Called with every new look, so it can be shown.</summary>
    public event Action<Palette>? Changed;

    public IReadOnlyList<ThemeChoice> Themes { get; }
    public IReadOnlyList<ModeChoice> Modes { get; }
    public IReadOnlyList<ColorChoice> ThemeColors { get; }

    /// <summary>The look in use.</summary>
    [ObservableProperty]
    public partial Palette Current { get; private set; } = null!;

    public bool IsStandard => _settings.Theme == ThemeKind.Standard;
    public bool IsFull => !IsStandard;
    public bool AsksCustom => IsStandard && _settings.Color == ThemeColor.Custom;
    public string FullNote => $"{_settings.Theme} has its own colors. Mode and Color are choices for the Standard theme.";

    private ThemeMode Mode => _settings.Mode != ThemeMode.MatchWindows ? _settings.Mode : _windows.IsDark ? ThemeMode.Dark : ThemeMode.Light;

    public Color CustomColor
    {
        get => Color.TryParse(_settings.CustomColor, out var color) ? color : Color.Parse(AppSettings.FirstCustomColor);
        set
        {
            if (Shades.Name(value) == Shades.Name(CustomColor))
                return;
            _settings.CustomColor = Shades.Name(value);
            Save();
        }
    }

    public string CustomNote => Shades.Name(Current.Accent) == Shades.Name(CustomColor)
        ? "Shown exactly as picked."
        : $"You picked {Shades.Name(CustomColor)}. It shows as {Shades.Name(Current.Accent)} here, so text stays readable.";

    /// <summary>Follows a change in Windows' own settings.</summary>
    public void Follow(WindowsLook windows)
    {
        _windows = windows;
        Refresh();
    }

    internal bool IsPicked(ThemeKind kind) => _settings.Theme == kind;
    internal bool IsPicked(ThemeMode mode) => _settings.Mode == mode;
    internal bool IsPicked(ThemeColor color) => _settings.Color == color;

    internal void Pick(ThemeKind kind)
    {
        _settings.Theme = kind;
        Save();
    }

    internal void Pick(ThemeMode mode)
    {
        _settings.Mode = mode;
        Save();
    }

    internal void Pick(ThemeColor color)
    {
        _settings.Color = color;
        Save();
    }

    internal Palette Look(ThemeKind kind) => kind == ThemeKind.Standard ? Look(_settings.Color) : Theme.Themes.Get(kind);

    internal Palette Look(ThemeColor color) => Theme.Themes.Standard(Mode, Theme.Themes.Asked(color, Mode == ThemeMode.Light, CustomColor, _windows.Accent));

    [RelayCommand]
    private void UseStandard() => Pick(ThemeKind.Standard);

    private void Save()
    {
        _settings.Save();
        Refresh();
    }

    private void Refresh()
    {
        Current = Look(_settings.Theme);
        OnPropertyChanged("");
        foreach (var choice in (IEnumerable<LookChoice>)[.. Themes, .. Modes, .. ThemeColors])
            choice.Refresh();
        Changed?.Invoke(Current);
    }
}

/// <summary>One choice on the Appearance page.</summary>
public abstract class LookChoice : ObservableObject
{
    public abstract bool IsPicked { get; set; }

    internal void Refresh() => OnPropertyChanged("");
}

/// <summary>A theme, with a small picture of it.</summary>
public sealed class ThemeChoice(ThemeKind kind, AppearanceViewModel page) : LookChoice
{
    public ThemeKind Kind => kind;
    public string Name => kind.ToString();
    private Palette Look => page.Look(kind);

    public IBrush Window => new SolidColorBrush(Look.Window);
    public IBrush Panel => new SolidColorBrush(Look.Panel);
    public IBrush Line => new SolidColorBrush(Look.Line);
    public IBrush Accent => new SolidColorBrush(Look.Accent);
    public IBrush Tint => new SolidColorBrush(Look.AccentTint);
    public Avalonia.CornerRadius Corner => new(Math.Min(Look.PanelCorner, 6));

    public override bool IsPicked
    {
        get => page.IsPicked(kind);
        set
        {
            if (value && !IsPicked)
                page.Pick(kind);
        }
    }
}

public sealed class ModeChoice(ThemeMode mode, string name, string? about, AppearanceViewModel page) : LookChoice
{
    public ThemeMode Mode => mode;
    public string Name => name;
    public string? About => about;

    public override bool IsPicked
    {
        get => page.IsPicked(mode);
        set
        {
            if (value && !IsPicked)
                page.Pick(mode);
        }
    }
}

public sealed class ColorChoice(ThemeColor color, string name, AppearanceViewModel page) : LookChoice
{
    public ThemeColor Color => color;
    public string Name => name;
    public IBrush Fill => new SolidColorBrush(page.Look(color).Accent);

    public override bool IsPicked
    {
        get => page.IsPicked(color);
        set
        {
            if (value && !IsPicked)
                page.Pick(color);
        }
    }
}
