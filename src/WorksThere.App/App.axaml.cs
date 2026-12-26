using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using WorksThere.App.Theme;
using WorksThere.App.ViewModels;
using WorksThere.App.Views;
using WorksThere.Menu;

namespace WorksThere.App;

public sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // The look of new settings, until the saved ones are read.
        ThemeApplier.Apply(this, new AppearanceViewModel(new()).Current);
    }

    /// <summary>Shows every look that's picked, and follows Windows when it changes.</summary>
    public void Follow(AppearanceViewModel appearance, Window window)
    {
        void Show(Palette theme)
        {
            ThemeApplier.Apply(this, theme);
            ThemeApplier.PaintTitleBar(window, theme);
        }
        void Read(PlatformColorValues colors) =>
            appearance.Follow(new(colors.ThemeVariant == PlatformThemeVariant.Dark, colors.AccentColor1));

        appearance.Changed += Show;
        if (PlatformSettings is { } platform)
        {
            Read(platform.GetColorValues());
            platform.ColorValuesChanged += (_, colors) => Dispatcher.UIThread.Post(() => Read(colors));
        }
        window.Opened += (_, _) => ThemeApplier.PaintTitleBar(window, appearance.Current);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var test = desktop.Args is [FeatureTest.Argument, var samples, var results] ? (Samples: samples, Results: results, Work: FeatureTest.CreateWorkFolder()) : default;
            var settings = AppSettings.Load(test.Work is null ? AppSettings.DefaultPath : Path.Combine(test.Work, "settings.json"));
            var model = new MainViewModel(
                settings, SetExplorerMenu, picturesFolder: test.Work is null ? null : Path.Combine(test.Work, "Pictures"), updates: OperatingSystem.IsWindows() && !Program.IsFromStore ? new ReleaseUpdates() : null, setMainMenu: SetMainMenuAsync, isFromStore: Program.IsFromStore);
            var window = new MainWindow { DataContext = model };
            Follow(model.Appearance, window);
            model.Updates.CloseRequested += window.Close;
            window.Closed += (_, _) => model.Updates.Closed();
            desktop.MainWindow = window;
            Program.Instance?.OnReceived(paths => Dispatcher.UIThread.Post(() =>
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Activate();
                _ = model.OpenPathsAsync(paths);
            }));
            if (test.Work is not null)
            {
                window.Opened += async (_, _) =>
                {
                    var everything = new FeatureTest(window, model, test.Samples, test.Results, test.Work);
                    await everything.RunAsync();
                    await model.FinishAsync();
                    Directory.Delete(test.Work, recursive: true);
                    desktop.Shutdown(everything.Failures == 0 ? 0 : 1);
                };
                base.OnFrameworkInitializationCompleted();
                return;
            }

            _ = model.Updates.StartAsync();
            // Files dropped on the app's icon arrive as arguments.
            if (desktop.Args is { Length: > 0 } paths)
                _ = model.AddPathsAsync(paths);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static bool SetExplorerMenu(bool on) =>
        Program.IsFromStore
            ? StoreMenu.Set(on)
            : OperatingSystem.IsWindows() && ExplorerMenu.Set(on, Environment.ProcessPath!);

    /// <summary>The entry is in one of the two menus, never in both.</summary>
    private static async Task<bool> SetMainMenuAsync(bool on)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        if (Program.IsFromStore)
            return StoreMenu.Set(on) && on;
        if (!on)
        {
            await MainMenu.RemoveAsync();
            return false;
        }
        var isThere = await MainMenu.AddAsync();
        // Written again each time, in case the app's folder has moved.
        ExplorerMenu.Set(!isThere, Environment.ProcessPath!);
        return isThere;
    }
}
