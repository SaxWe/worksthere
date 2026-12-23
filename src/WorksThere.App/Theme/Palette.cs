using Avalonia;
using Avalonia.Media;

namespace WorksThere.App.Theme;

/// <summary>Everything a theme decides: colors, fonts, corners and the picture behind the window.</summary>
public sealed record Palette
{
    public required Color Window { get; init; }

    /// <summary>What the window fades into at the bottom, or null for one color.</summary>
    public Color? WindowEnd { get; init; }
    public required Color Panel { get; init; }
    public required Color Line { get; init; }
    public required Color Hover { get; init; }
    public required Color Ink { get; init; }
    public required Color QuietInk { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentTint { get; init; }
    public required Color OnAccent { get; init; }
    public required Color Problem { get; init; }

    /// <summary>The window's title bar, on Windows 11. Null follows the window.</summary>
    public Color? Bar { get; init; }
    public Color? BarInk { get; init; }

    /// <summary>Colors of the picture that text can be on.</summary>
    public IReadOnlyList<Color> Under { get; init; } = [];
    public Art Art { get; init; }

    /// <summary>Null is the font of Windows.</summary>
    public string? Font { get; init; }
    public string? HeadingFont { get; init; }
    public double PanelCorner { get; init; } = 10;
    public double CardCorner { get; init; } = 8;
    public double ButtonCorner { get; init; } = 8;
    public double SmallCorner { get; init; } = 6;
    public double LineWidth { get; init; } = 1;

    /// <summary>Edges that make buttons stand out and boxes lie deeper, as in old Windows.</summary>
    public BoxShadows Raised { get; init; }
    public BoxShadows Sunken { get; init; }

    public bool IsDark => Shades.Brightness(Panel) < 0.2;

    /// <summary>The hardest to read pair of colors. Guidelines ask for at least 4.5.</summary>
    public double LowestContrast
    {
        get
        {
            IEnumerable<Color> grounds = [Window, WindowEnd ?? Window, Panel, Hover, AccentTint, .. Under];
            return grounds.SelectMany(g => new[] { (Ink, g), (QuietInk, g), (Accent, g) })
                .Concat([(OnAccent, Accent), (OnAccent, AccentHover), (Problem, Panel), (BarInk ?? Ink, Bar ?? Window)])
                .Min(pair => Shades.Contrast(pair.Item1, pair.Item2));
        }
    }
}

/// <summary>Calculates with colors.</summary>
public static class Shades
{
    public static Color Mix(Color from, Color to, double share)
    {
        byte Part(byte a, byte b) => (byte)Math.Round(a + (b - a) * share);
        return Color.FromRgb(Part(from.R, to.R), Part(from.G, to.G), Part(from.B, to.B));
    }

    /// <summary>How bright a color looks, from 0 to 1. Follows WCAG, the guidelines for readable text.</summary>
    public static double Brightness(Color color)
    {
        static double Part(byte value)
        {
            var v = value / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(color.R) + 0.7152 * Part(color.G) + 0.0722 * Part(color.B);
    }

    public static double Contrast(Color a, Color b)
    {
        var (x, y) = (Brightness(a), Brightness(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <param name="hue">In degrees.</param>
    /// <param name="saturation">From 0 to 100, as is <paramref name="lightness"/>.</param>
    public static Color FromHsl(double hue, double saturation, double lightness) =>
        new HslColor(1, hue, Math.Clamp(saturation / 100, 0, 1), Math.Clamp(lightness / 100, 0, 1)).ToRgb();

    public static string Name(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
