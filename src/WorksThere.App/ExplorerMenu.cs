using System.Runtime.Versioning;
using Microsoft.Win32;
using WorksThere.Core;

namespace WorksThere.App;

/// <summary>
/// The "Open in WorksThere" entry in File Explorer's right-click menu. It's added for
/// the current user only, on the photo and video types the app opens.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ExplorerMenu
{
    public const string Label = "Open in WorksThere";
    public const string DefaultRoot = @"Software\Classes\SystemFileAssociations";
    private const string Entry = "WorksThere.Open";

    /// <summary>Adds or removes the entry. Returns false if Windows didn't allow it.</summary>
    /// <param name="root">Where to write under HKEY_CURRENT_USER. Tests use another place.</param>
    public static bool Set(bool on, string app, string root = DefaultRoot)
    {
        try
        {
            foreach (var extension in PhotoFormats.Extensions.Concat(VideoFormats.Extensions))
            {
                var path = $@"{root}\{extension}\shell\{Entry}";
                if (!on)
                {
                    Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                    continue;
                }

                using var entry = Registry.CurrentUser.CreateSubKey(path);
                entry.SetValue("MUIVerb", Label);
                entry.SetValue("Icon", $"\"{app}\"");
                // Without this, Windows hides the entry when more than 15 files are selected.
                entry.SetValue("MultiSelectModel", "Player");
                using var command = entry.CreateSubKey("command");
                command.SetValue("", $"\"{app}\" \"%1\"");
            }
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
