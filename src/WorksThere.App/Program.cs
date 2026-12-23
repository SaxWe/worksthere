using Avalonia;

namespace WorksThere.App;

internal static class Program
{
    /// <summary>Receives photos from later copies of the app. Null when the app runs inside tests.</summary>
    public static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        using var instance = new SingleInstance();
        if (!instance.Start(args))
            return;
        Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
