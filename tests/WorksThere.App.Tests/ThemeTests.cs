using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WorksThere.App.Theme;
using WorksThere.App.ViewModels;
using WorksThere.App.Views;
using Xunit;

namespace WorksThere.App.Tests;

public sealed class ThemeTests
{
    public static TheoryData<ThemeKind> FullThemes => [.. Enum.GetValues<ThemeKind>().Where(k => k != ThemeKind.Standard)];

    [Theory]
    [MemberData(nameof(FullThemes))]
    public void Full_themes_are_readable(ThemeKind kind) =>
        Assert.True(Themes.Get(kind).LowestContrast >= 4.5, $"{kind}: {Themes.Get(kind).LowestContrast:0.00}");

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    [InlineData(ThemeMode.Black)]
    public void Any_color_is_made_readable(ThemeMode mode)
    {
        var colors = Enum.GetValues<ThemeColor>().Select(c => Themes.Asked(c, mode == ThemeMode.Light, Color.Parse("#E0B400"), Color.Parse("#0078D4")))
            .Concat(
                from hue in Enumerable.Range(0, 24)
                from saturation in new[] { 0, 40, 100 }
                from lightness in new[] { 0, 25, 50, 75, 100 }
                select Shades.FromHsl(hue * 15, saturation, lightness));
        foreach (var color in colors)
        {
            var theme = Themes.Standard(mode, color);
            Assert.True(theme.LowestContrast >= 4.5, $"{mode} {Shades.Name(color)}: {theme.LowestContrast:0.00}");
        }
    }

    [Fact]
    public void Black_is_truly_black() =>
        Assert.Equal(Colors.Black, Themes.Standard(ThemeMode.Black, Color.Parse("#5CC4AE")).Window);

    [Fact]
    public void Match_windows_follows_a_change()
    {
        var page = new AppearanceViewModel(new());
        Assert.False(page.Current.IsDark);
        page.Follow(new(true, Colors.Red));
        Assert.True(page.Current.IsDark);
        page.Modes.Single(m => m.Mode == ThemeMode.Light).IsPicked = true;
        Assert.False(page.Current.IsDark);
    }

    [Fact]
    public void An_unreadable_custom_color_is_explained()
    {
        var page = new AppearanceViewModel(new() { Color = ThemeColor.Custom }) { CustomColor = Color.Parse("#FFFF00") };
        Assert.Contains("You picked #FFFF00", page.CustomNote);
        page.CustomColor = Color.Parse("#004080");
        Assert.Equal("Shown exactly as picked.", page.CustomNote);
    }

    [AvaloniaFact]
    public void Every_theme_has_its_fonts()
    {
        foreach (var name in Enum.GetValues<ThemeKind>().Where(k => k != ThemeKind.Standard).Select(Themes.Get).SelectMany(t => new[] { t.Font!, t.HeadingFont! }).Distinct())
        {
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface($"avares://WorksThere/Assets/Fonts#{name}"), out var found));
            Assert.StartsWith(name, found!.FamilyName);
        }
    }

    [AvaloniaFact]
    public void Every_look_can_be_shown()
    {
        var model = new MainViewModel(new AppSettings(), _ => true);
        var window = new MainWindow { DataContext = model };
        ((App)Avalonia.Application.Current!).Follow(model.Appearance, window);
        window.Show();
        try
        {
            foreach (var theme in model.Appearance.Themes)
            {
                theme.IsPicked = true;
                Assert.Equal(theme.Kind != ThemeKind.Standard, model.Appearance.IsFull);
                Capture(window, $"theme-{theme.Name}");
                model.OpenSettingsCommand.Execute(null);
                model.ShowAppearanceCommand.Execute(null);
                Capture(window, $"theme-{theme.Name}-settings");
                model.CloseSettingsCommand.Execute(null);
            }
            model.Appearance.Themes[0].IsPicked = true;
            model.Appearance.ThemeColors.Single(c => c.Color == ThemeColor.Custom).IsPicked = true;
            foreach (var mode in model.Appearance.Modes)
            {
                mode.IsPicked = true;
                Capture(window, $"mode-{mode.Mode}");
                model.OpenSettingsCommand.Execute(null);
                model.ShowAppearanceCommand.Execute(null);
                Capture(window, $"mode-{mode.Mode}-settings");
                model.CloseSettingsCommand.Execute(null);
            }
        }
        finally
        {
            ThemeApplier.Apply(Avalonia.Application.Current!, new AppearanceViewModel(new()).Current);
        }
    }

    private static void Capture(Window window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("WORKSTHERE_SCREENSHOTS") is { Length: > 0 } folder)
            frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
