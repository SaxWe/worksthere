using Velopack;
using Velopack.Sources;

namespace WorksThere.App;

/// <summary>Finds, downloads and installs new versions.</summary>
public interface IUpdates
{
    /// <summary>False for a copy that wasn't put there by the installer. It can't update itself.</summary>
    bool IsInstalled { get; }

    /// <summary>The installed version, or null if the app isn't installed.</summary>
    string? Version { get; }

    /// <summary>A version that was downloaded before, and only has to be installed.</summary>
    string? Waiting { get; }

    /// <summary>Goes online to look for a newer version. Null means this is the newest.</summary>
    Task<string?> FindAsync();

    /// <summary>Downloads the version that was found.</summary>
    Task DownloadAsync(Action<int> percent);

    /// <summary>Installs the downloaded version as soon as the app has closed.</summary>
    void InstallAfterClosing(bool opensAgain);
}

/// <summary>
/// Updates from the project's Releases page on GitHub. Only public files are requested, and nothing
/// about the user or the PC is sent. Every download is checked against the checksum in the release.
/// </summary>
public sealed class ReleaseUpdates : IUpdates
{
    public const string Project = "https://github.com/SaxWe/worksthere";

    /// <summary>
    /// Names a folder to update from instead, for testing an update without publishing it. Public versions ignore it,
    /// so nothing else on the PC can point them to other updates.
    /// </summary>
    public const string FolderVariable = "WORKSTHERE_UPDATES";

    public static string? PracticeFolder =>
#if PUBLIC_VERSION
        null;
#else
        Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder && Directory.Exists(folder) ? folder : null;
#endif

    private readonly UpdateManager _manager = new(
        PracticeFolder is { } folder
            ? new SimpleFileSource(new DirectoryInfo(folder))
            : new GithubSource(Project, accessToken: null, prerelease: false));
    private UpdateInfo? _found;

    public bool IsInstalled => _manager.IsInstalled;
    public string? Version => _manager.CurrentVersion?.ToString();
    public string? Waiting => IsInstalled ? _manager.UpdatePendingRestart?.Version.ToString() : null;

    public async Task<string?> FindAsync()
    {
        _found = await _manager.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync(Action<int> percent) =>
        _found is { } found ? _manager.DownloadUpdatesAsync(found, percent) : Task.CompletedTask;

    public void InstallAfterClosing(bool opensAgain)
    {
        if (IsInstalled && _manager.UpdatePendingRestart is { } ready)
            _manager.WaitExitThenApplyUpdates(ready, silent: !opensAgain, restart: opensAgain);
    }
}
