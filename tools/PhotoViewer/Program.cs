using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace PhotoViewer;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<ViewerApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class ViewerApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new ViewerWindow(desktop.Args is [var path, ..] ? path : ".");
        base.OnFrameworkInitializationCompleted();
    }
}
