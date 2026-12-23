using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using WorksThere.App.ViewModels;
using WorksThere.App.Views;

namespace WorksThere.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AppSettings.Load(AppSettings.DefaultPath);
            // Written again each time, in case the app's folder has moved.
            if (settings.ExplorerMenu)
                SetExplorerMenu(true);

            var model = new MainViewModel(settings, SetExplorerMenu);
            var window = new MainWindow { DataContext = model };
            desktop.MainWindow = window;
            Program.Instance?.OnReceived(paths => Dispatcher.UIThread.Post(() =>
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Activate();
                _ = model.OpenPathsAsync(paths);
            }));
            // Files dropped on the app's icon arrive as arguments.
            if (desktop.Args is { Length: > 0 } paths)
                _ = model.AddPathsAsync(paths);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static bool SetExplorerMenu(bool on) =>
        OperatingSystem.IsWindows() && ExplorerMenu.Set(on, Environment.ProcessPath!);
}
