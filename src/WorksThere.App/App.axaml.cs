using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
            var model = new MainViewModel(AppSettings.Load(AppSettings.DefaultPath));
            desktop.MainWindow = new MainWindow { DataContext = model };
            // Files dropped on the app's icon arrive as arguments.
            if (desktop.Args is { Length: > 0 } paths)
                _ = model.AddPathsAsync(paths);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
