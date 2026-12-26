using Avalonia.Media;

namespace WorksThere.App.Theme;

public enum ThemeKind
{
    Standard,
    Midnight,
    Forest,
    Retro,
    Terminal,
    Sunset,
    Paper,
    Candy,
    Blueprint,
}

public enum ThemeMode
{
    MatchWindows,
    Light,
    Dark,

    /// <summary>True black, which OLED screens don't have to light.</summary>
    Black,
}

public enum ThemeColor
{
    /// <summary>The main color, which the icon has too.</summary>
    Blue,
    Green,
    Purple,
    Pink,
    Red,
    Orange,
    Gray,
    MatchWindows,
    Custom,
}

/// <summary>Every color in the app. Change the look here; no other file sets a color.</summary>
public static class Themes
{
    private static readonly Dictionary<ThemeColor, (string Light, string Dark)> Accents = new()
    {
        [ThemeColor.Blue] = ("#1F5FBF", "#7DB0FF"),
        [ThemeColor.Green] = ("#0F6B5C", "#5CC4AE"),
        [ThemeColor.Purple] = ("#7040B8", "#C0A0FF"),
        [ThemeColor.Pink] = ("#B82C78", "#FF94C7"),
        [ThemeColor.Red] = ("#B83232", "#FF9088"),
        [ThemeColor.Orange] = ("#A84E0C", "#FFAE66"),
        [ThemeColor.Gray] = ("#55606A", "#B8C2CA"),
    };

    /// <summary>The color that is asked for, before it's made readable.</summary>
    public static Color Asked(ThemeColor color, bool isLight, Color custom, Color windows) => color switch
    {
        ThemeColor.Custom => custom,
        ThemeColor.MatchWindows => windows,
        _ => Color.Parse(isLight ? Accents[color].Light : Accents[color].Dark),
    };

    /// <summary>The Standard theme in one mode, with a hint of the accent in every gray.</summary>
    /// <param name="mode">Light, Dark or Black.</param>
    public static Palette Standard(ThemeMode mode, Color accent)
    {
        var isLight = mode == ThemeMode.Light;
        var asked = accent.ToHsl();
        var (hue, saturation) = (asked.H, asked.S * 100);
        var hint = saturation < 14 ? saturation * 0.2 : isLight ? 9 : 10;
        double[] levels = mode switch
        {
            ThemeMode.Light => [95.5, 100, 85, 94, 11, 36],
            ThemeMode.Black => [0, 5, 24, 11, 94, 72],
            _ => [13, 17.5, 32, 22, 94, 79],
        };
        Color Gray(int level, double strength = 1) => Shades.FromHsl(hue, hint * strength, levels[level]);
        var (window, panel, hover) = (Gray(0), Gray(1), Gray(3));

        // Lighter or darker until text in it can be read everywhere.
        var lightness = asked.L * 100;
        while (true)
        {
            var tint = Shades.Mix(panel, accent, isLight ? 0.12 : 0.17);
            var on = Shades.Contrast(Colors.White, accent) >= Shades.Contrast(Color.Parse("#101414"), accent) ? Colors.White : Color.Parse("#101414");
            var press = Shades.Mix(accent, on == Colors.White ? Colors.Black : Colors.White, 0.18);
            if (lightness is < 0 or > 100 || new[] { window, panel, hover, tint, on }.All(c => Shades.Contrast(accent, c) >= 4.6))
            {
                return new()
                {
                    Window = window,
                    Panel = panel,
                    Line = Gray(2),
                    Hover = hover,
                    Ink = Gray(4, isLight ? 2 : 1),
                    QuietInk = Gray(5),
                    Accent = accent,
                    AccentHover = press,
                    AccentTint = tint,
                    OnAccent = on,
                    Problem = Color.Parse(isLight ? "#A82E1A" : "#FF9A86"),
                };
            }
            lightness += isLight ? -0.5 : 0.5;
            accent = Shades.FromHsl(hue, saturation, lightness);
        }
    }

    public static Palette Get(ThemeKind kind) => Full[kind];

    /// <summary>The themes that decide everything themselves.</summary>
    private static readonly Dictionary<ThemeKind, Palette> Full = new()
    {
        [ThemeKind.Midnight] = Make("#0C1230", "#151D42", "#34406F", "#1E2855", "#EEF1FF", "#AEB9E3", "#BAC6FF", "#D6DEFF", "#27326A", "#0C1230", "#FFA3A8") with
        {
            Art = Art.NightSky, Under = [Color.Parse("#1A2350")],
            Font = "Sora", HeadingFont = "Sora", PanelCorner = 14, CardCorner = 14, ButtonCorner = 10,
        },
        [ThemeKind.Forest] = Make("#16241B", "#1F3126", "#3F5846", "#294032", "#F0F3E4", "#B5C6AE", "#B4D582", "#CBE5A2", "#33502F", "#16241B", "#FFAE94") with
        {
            Art = Art.Trees, Under = [Color.Parse("#1C2F22"), Color.Parse("#213828")],
            Font = "Nunito Sans", HeadingFont = "Bitter", PanelCorner = 16, CardCorner = 16, ButtonCorner = 22,
        },
        [ThemeKind.Retro] = Make("#C3C3C3", "#FFFFFF", "#808080", "#D8D8D8", "#000000", "#3C3C3C", "#000080", "#1010A0", "#CDD3EE", "#FFFFFF", "#A00000") with
        {
            Bar = Color.Parse("#000080"), BarInk = Colors.White,
            Font = "Arimo", HeadingFont = "Arimo", PanelCorner = 0, CardCorner = 0, ButtonCorner = 0, SmallCorner = 0, LineWidth = 0,
            Raised = BoxShadows.Parse("inset -1 -1 0 0 #202020, inset 1 1 0 0 #FFFFFF, inset -2 -2 0 0 #808080, inset 2 2 0 0 #E4E4E4"),
            Sunken = BoxShadows.Parse("inset 1 1 0 0 #808080, inset -1 -1 0 0 #FFFFFF, inset 2 2 0 0 #202020, inset -2 -2 0 0 #DADADA"),
        },
        [ThemeKind.Terminal] = Make("#06110A", "#081A0E", "#2A6B3F", "#0E2A17", "#B9FFCB", "#74CC8D", "#5DF28A", "#9BFFB8", "#103A1E", "#04140A", "#FFB45E") with
        {
            Art = Art.Scanlines, Under = [Color.Parse("#0A1A10")],
            Font = "IBM Plex Mono", HeadingFont = "IBM Plex Mono", PanelCorner = 0, CardCorner = 0, ButtonCorner = 0, SmallCorner = 0,
        },
        [ThemeKind.Sunset] = Make("#FFE6D2", "#FFF8F2", "#E9B7A8", "#FFEBDD", "#3A1630", "#734257", "#A82453", "#8A1941", "#FFDCD3", "#FFFFFF", "#9C2A0C") with
        {
            WindowEnd = Color.Parse("#F8C9CC"), Art = Art.LowSun, Under = [Color.Parse("#FFD0A8")],
            Font = "Figtree", HeadingFont = "Figtree", PanelCorner = 18, CardCorner = 18, ButtonCorner = 24, SmallCorner = 12,
        },
        [ThemeKind.Paper] = Make("#FBFBF7", "#FFFFFF", "#B9C3D6", "#EFF3FA", "#1B2233", "#505B73", "#1F3F9A", "#152E75", "#E3EAF9", "#FFFFFF", "#B0262E") with
        {
            Art = Art.RuledPaper, Under = [Color.Parse("#DCE6F3"), Color.Parse("#F3C9CC")],
            Font = "Source Serif 4", HeadingFont = "Source Serif 4", PanelCorner = 3, CardCorner = 3, ButtonCorner = 3, SmallCorner = 3,
        },
        [ThemeKind.Candy] = Make("#FFE1EF", "#FFFFFF", "#F6A9CD", "#FFF0F7", "#4A1238", "#7C3F66", "#B8136F", "#960C59", "#D3F7E8", "#FFFFFF", "#A32A12") with
        {
            Art = Art.Dots, Under = [Color.Parse("#FFD3E7")],
            Font = "Nunito", HeadingFont = "Fredoka", PanelCorner = 24, CardCorner = 18, ButtonCorner = 30, SmallCorner = 16, LineWidth = 2,
        },
        [ThemeKind.Blueprint] = Make("#123B78", "#16447F", "#7FA6DA", "#1D4F90", "#F4F8FF", "#C5D8F4", "#FFFFFF", "#D6E6FF", "#26599B", "#123B78", "#FFC9B8") with
        {
            Art = Art.Grid, Under = [Color.Parse("#1C4788")],
            Font = "IBM Plex Sans", HeadingFont = "IBM Plex Mono", PanelCorner = 0, CardCorner = 0, ButtonCorner = 0, SmallCorner = 0,
        },
    };

    private static Palette Make(
        string window, string panel, string line, string hover, string ink, string quietInk,
        string accent, string accentHover, string accentTint, string onAccent, string problem) => new()
        {
            Window = Color.Parse(window),
            Panel = Color.Parse(panel),
            Line = Color.Parse(line),
            Hover = Color.Parse(hover),
            Ink = Color.Parse(ink),
            QuietInk = Color.Parse(quietInk),
            Accent = Color.Parse(accent),
            AccentHover = Color.Parse(accentHover),
            AccentTint = Color.Parse(accentTint),
            OnAccent = Color.Parse(onAccent),
            Problem = Color.Parse(problem),
        };
}
