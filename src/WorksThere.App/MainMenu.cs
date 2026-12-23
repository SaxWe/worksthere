using System.Diagnostics;
using System.Runtime.Versioning;

namespace WorksThere.App;

/// <summary>
/// Puts "Open in WorksThere" in the main right-click menu of Windows 11. Windows only allows that for
/// a small signed package, which is registered here for the current user. Where that isn't possible,
/// the entry from <see cref="ExplorerMenu"/> stays under "Show more options".
/// </summary>
[SupportedOSPlatform("windows")]
public static class MainMenu
{
    /// <summary>The name in packaging/menu/AppxManifest.xml.</summary>
    public const string Package = "SaxWe.WorksThere.Menu";
    private const string PackageFile = "WorksThere.Menu.msix";
    private const string LibraryFile = "WorksThere.Menu.dll";
    private const string DoneFile = "added.txt";

    // The menu holds on to its library, so that isn't in the app's own folder. An update replaces that folder.
    private static readonly string Source = Path.Combine(AppContext.BaseDirectory, "menu");
    private static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "right-click-menu"));

    /// <summary>Whether this copy of the app and this Windows can have the entry at all.</summary>
    public static bool IsPossible { get; } =
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        && File.Exists(Path.Combine(Source, PackageFile))
        && File.Exists(Path.Combine(Root, "..", "Update.exe"));

    /// <summary>Adds the entry. Returns false if Windows didn't accept it.</summary>
    public static async Task<bool> AddAsync()
    {
        if (!IsPossible)
            return false;
        try
        {
            // Every version has a folder of its own, named after what's in it.
            var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                await File.ReadAllBytesAsync(Path.Combine(Source, PackageFile))))[..12];
            var folder = Path.Combine(Root, name);
            if (File.Exists(Path.Combine(folder, DoneFile)))
                return true;

            Directory.CreateDirectory(folder);
            foreach (var file in new[] { PackageFile, LibraryFile })
                File.Copy(Path.Combine(Source, file), Path.Combine(folder, file), overwrite: true);
            if (!await RunAsync($"{RemoveCommand}; Add-AppxPackage -Path {Quote(Path.Combine(folder, PackageFile))} -ExternalLocation {Quote(folder)}"))
                return false;
            await File.WriteAllTextAsync(Path.Combine(folder, DoneFile), "");
            RemoveFolders(except: folder);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task RemoveAsync()
    {
        if (!IsPossible || !Directory.Exists(Root))
            return; // It was never added.
        if (await RunAsync(RemoveCommand))
            RemoveFolders();
    }

    /// <summary>For the uninstaller, which waits up to half a minute.</summary>
    public static void Remove() => Task.Run(RemoveAsync).Wait(TimeSpan.FromSeconds(25));

    private const string RemoveCommand = $"Get-AppxPackage {Package} | Remove-AppxPackage";

    private static void RemoveFolders(string? except = null)
    {
        foreach (var folder in Directory.EnumerateDirectories(Root).Where(f => f != except))
        {
            try
            {
                File.Delete(Path.Combine(folder, DoneFile));
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still in use. It goes the next time.
            }
        }
    }

    private static string Quote(string path) => $"'{path.Replace("'", "''")}'";

    /// <summary>Windows PowerShell is the way Microsoft documents for installers to register a package.</summary>
    private static async Task<bool> RunAsync(string command)
    {
        var start = new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", $"$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; {command}"])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        // A PowerShell 7 that started the app would pass on modules that don't work here.
        start.Environment.Remove("PSModulePath");
        try
        {
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(1));
            return process.ExitCode == 0;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or TimeoutException)
        {
            return false;
        }
    }
}
