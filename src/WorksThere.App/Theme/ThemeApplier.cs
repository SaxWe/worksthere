using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace WorksThere.App.Theme;

/// <summary>Hands a theme to everything on the screen. The names here are the ones Styles.axaml uses.</summary>
public static partial class ThemeApplier
{
    public static void Apply(Application app, Palette theme)
    {
        IBrush window = theme.WindowEnd is { } end
            ? new LinearGradientBrush
            {
                StartPoint = new(0, 0, RelativeUnit.Relative),
                EndPoint = new(0, 1, RelativeUnit.Relative),
                GradientStops = [new(theme.Window, 0), new(end, 1)],
            }
            : new SolidColorBrush(theme.Window);
        var resources = new Dictionary<string, object>
        {
            ["WindowBrush"] = window,
            ["PanelBrush"] = new SolidColorBrush(theme.Panel),
            ["LineBrush"] = new SolidColorBrush(theme.Line),
            ["HoverBrush"] = new SolidColorBrush(theme.Hover),
            ["InkBrush"] = new SolidColorBrush(theme.Ink),
            ["QuietInkBrush"] = new SolidColorBrush(theme.QuietInk),
            ["AccentBrush"] = new SolidColorBrush(theme.Accent),
            ["AccentHoverBrush"] = new SolidColorBrush(theme.AccentHover),
            ["AccentTintBrush"] = new SolidColorBrush(theme.AccentTint),
            ["OnAccentBrush"] = new SolidColorBrush(theme.OnAccent),
            ["ProblemBrush"] = new SolidColorBrush(theme.Problem),
            ["DimBrush"] = new SolidColorBrush(theme.Window, 0.75),
            ["WindowArt"] = theme.Art,
            ["WindowArtPaint"] = theme.Under.Select(c => (IBrush)new SolidColorBrush(c)).ToArray(),
            ["BodyFont"] = FontOf(theme.Font),
            ["HeadingFont"] = FontOf(theme.HeadingFont),
            ["PanelCorner"] = new CornerRadius(theme.PanelCorner),
            ["CardCorner"] = new CornerRadius(theme.CardCorner),
            ["ButtonCorner"] = new CornerRadius(theme.ButtonCorner),
            ["SmallCorner"] = new CornerRadius(theme.SmallCorner),
            ["LineThickness"] = new Thickness(theme.LineWidth),
            ["RaisedShadow"] = theme.Raised,
            ["SunkenShadow"] = theme.Sunken,
            ["CheckCorner"] = new CornerRadius(Math.Min(theme.SmallCorner, 5)),
            // Avalonia's own controls use these two.
            ["ControlCornerRadius"] = new CornerRadius(Math.Min(theme.SmallCorner, 12)),
            ["OverlayCornerRadius"] = new CornerRadius(Math.Min(theme.PanelCorner, 12)),
        };
        foreach (var (name, value) in resources)
            app.Resources[name] = value;

        foreach (var (name, color) in ForControls(theme))
            app.Resources[$"System{name}Color"] = color;
        app.RequestedThemeVariant = theme.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    private static FontFamily FontOf(string? name) =>
        name is null ? FontFamily.Default : new FontFamily($"avares://WorksThere/Assets/Fonts#{name}");

    /// <summary>The same colors under the names Avalonia's own controls know.</summary>
    private static Dictionary<string, Color> ForControls(Palette theme) => new()
    {
        ["Accent"] = theme.Accent,
        ["AccentDark1"] = theme.AccentHover,
        ["AccentDark2"] = theme.AccentHover,
        ["AccentDark3"] = theme.AccentHover,
        ["AccentLight1"] = theme.AccentHover,
        ["AccentLight2"] = theme.AccentHover,
        ["AccentLight3"] = theme.AccentHover,
        ["RegionColor"] = theme.Window,
        ["ErrorText"] = theme.Problem,
        ["BaseHigh"] = theme.Ink,
        ["BaseMediumHigh"] = Shades.Mix(theme.Ink, theme.Panel, 0.15),
        ["BaseMedium"] = theme.QuietInk,
        ["BaseMediumLow"] = Shades.Mix(theme.QuietInk, theme.Panel, 0.35),
        ["BaseLow"] = theme.Line,
        ["AltHigh"] = theme.Panel,
        ["AltMediumHigh"] = theme.Panel,
        ["AltMedium"] = theme.Panel,
        ["AltMediumLow"] = theme.Panel,
        ["AltLow"] = theme.Panel,
        ["ChromeAltLow"] = theme.Ink,
        ["ChromeBlackHigh"] = theme.Ink,
        ["ChromeBlackMedium"] = theme.QuietInk,
        ["ChromeBlackMediumLow"] = theme.QuietInk,
        ["ChromeBlackLow"] = theme.Line,
        ["ChromeDisabledHigh"] = theme.Line,
        ["ChromeDisabledLow"] = theme.QuietInk,
        ["ChromeGray"] = theme.QuietInk,
        ["ChromeHigh"] = theme.Line,
        ["ChromeLow"] = theme.Panel,
        ["ChromeMedium"] = theme.Panel,
        ["ChromeMediumLow"] = theme.Panel,
        ["ChromeWhite"] = theme.OnAccent,
        ["ListLow"] = theme.Hover,
        ["ListMedium"] = theme.Line,
    };

    private const int CaptionColor = 35;
    private const int TextColor = 36;

    /// <summary>Gives the title bar the theme's color. Windows 10 can't, and leaves it as it is.</summary>
    public static void PaintTitleBar(Window window, Palette theme)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || window.TryGetPlatformHandle() is not { Handle: var handle })
            return;
        static uint Number(Color color) => (uint)(color.R | color.G << 8 | color.B << 16);
        var (bar, ink) = (Number(theme.Bar ?? theme.Window), Number(theme.BarInk ?? theme.Ink));
        _ = DwmSetWindowAttribute(handle, CaptionColor, in bar, sizeof(uint));
        _ = DwmSetWindowAttribute(handle, TextColor, in ink, sizeof(uint));
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in uint value, int size);
}
