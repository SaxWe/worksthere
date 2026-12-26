namespace WorksThere.Menu;

/// <summary>
/// Whether "Open in WorksThere" is shown, for the version from the Microsoft Store. Its package always has the entry,
/// so the app leaves a file for the entry to find. The file is in the package's own data folder, which Windows removes
/// with the app. Both the app and the menu library use this.
/// </summary>
public static class StoreMenu
{
    private const string OnFile = "right-click-menu-on.txt";

    public static bool Set(bool on)
    {
        if (PathFor(AppContext.BaseDirectory) is not { } file)
            return false;
        try
        {
            if (on)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "");
            }
            else
            {
                File.Delete(file);
            }
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return !on; // It was never on.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="package">The folder that the package is installed in.</param>
    public static bool IsOn(string package) => PathFor(package) is { } file && File.Exists(file);

    private static string? PathFor(string package) => FamilyOf(package) is { } family
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family, "LocalState", OnFile)
        : null;

    /// <summary>Windows calls the folder "Name_1.0.0.0_x64__publisher", and the data folder "Name_publisher".</summary>
    public static string? FamilyOf(string package) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(package)).Split('_') is [var name, _, _, _, var publisher]
            ? $"{name}_{publisher}"
            : null;
}
