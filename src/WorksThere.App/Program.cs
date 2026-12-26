using Avalonia;
using Velopack;

namespace WorksThere.App;

internal static class Program
{
    /// <summary>Receives photos from later copies of the app. Null when the app runs inside tests.</summary>
    public static SingleInstance? Instance { get; private set; }

    /// <summary>Whether this is the version for the Microsoft Store, which installs, updates and uninstalls it.</summary>
    public static bool IsFromStore =>
#if STORE_VERSION
        true;
#else
        false;
#endif

    [STAThread]
    public static void Main(string[] args)
    {
        if (!IsFromStore)
            RunInstaller();

        args = [.. args.Where(a => a.Length > 0).Select(a => a == FeatureTest.Argument ? a : Path.GetFullPath(a))];
        // Windows can start the app inside the folder of a file, and looks there for programs and libraries.
        if (OperatingSystem.IsWindows())
            Environment.CurrentDirectory = Environment.SystemDirectory;

        using var instance = new SingleInstance();
        if (!instance.Start(args is [FeatureTest.Argument, ..] ? [] : args))
            return;
        Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static void RunInstaller()
    {
        // The installer and uninstaller start the app too, for a moment and without a window. Downloaded updates
        // aren't installed here: another copy may be in the middle of converting files. They wait until it closes.
        var installer = VelopackApp.Build().SetAutoApplyOnStartup(false);
        if (OperatingSystem.IsWindows())
            installer.OnBeforeUninstallFastCallback(_ => Uninstall());
        installer.Run();
    }

    /// <summary>Takes away what the app added outside its own folder. Converted files stay.</summary>
    private static void Uninstall()
    {
        if (OperatingSystem.IsWindows())
        {
            ExplorerMenu.Set(false, Environment.ProcessPath!);
            MainMenu.Remove();
        }
        AppSettings.DeleteFolder();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
