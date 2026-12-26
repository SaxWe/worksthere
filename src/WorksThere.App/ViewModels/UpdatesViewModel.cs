using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WorksThere.App.ViewModels;

/// <summary>Looks for new versions, if that's on, and says when one is ready.</summary>
public sealed partial class UpdatesViewModel(AppSettings settings, IUpdates? updates = null, bool isFromStore = false) : ObservableObject
{
    private bool _opensAgain;

    /// <summary>Asks the window to close, so the new version can be installed.</summary>
    public event Action? CloseRequested;

    /// <summary>Whether the app updates itself. If not, the Microsoft Store does.</summary>
    public bool UpdatesItself => !isFromStore;

    /// <summary>When the app goes online, for the About page.</summary>
    public string OnlineNote => UpdatesItself
        ? "This app only goes online to check for updates, which can be turned off in Settings."
        : "This app never goes online. The Microsoft Store updates it.";

    /// <summary>What's happening, in a full sentence.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial bool IsChecking { get; private set; }

    /// <summary>The version that's downloaded and waits for the app to close.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadyNote))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial string? Ready { get; private set; }

    public string ReadyNote => $"WorksThere {Ready} is ready. It installs when you close the app.";

    public bool IsOn
    {
        get => settings.CheckForUpdates;
        set
        {
            if (value == settings.CheckForUpdates)
                return;
            settings.CheckForUpdates = value;
            settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Called when the app opens. Never goes online if the setting is off.</summary>
    public async Task StartAsync()
    {
        if (updates is not { IsInstalled: true })
            return;
        if (updates.Waiting is { } waiting)
            SetReady(waiting);
        else if (IsOn)
            await CheckAsync();
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (updates is not { IsInstalled: true })
        {
            Status = "This copy wasn't installed, so it can't update itself. Use the installer to get updates.";
            return;
        }

        IsChecking = true;
        Status = "Checking for updates…";
        try
        {
            // Off the window's thread, because unpacking a large update takes a while.
            if (await Task.Run(updates.FindAsync) is not { } version)
            {
                Status = "This is the newest version.";
                return;
            }
            Status = $"Downloading version {version}…";
            var shown = new Progress<int>(p =>
            {
                if (IsChecking)
                    Status = $"Downloading version {version}… {p}%";
            });
            await Task.Run(() => updates.DownloadAsync(((IProgress<int>)shown).Report));
            SetReady(version);
        }
        catch (Exception)
        {
            // No internet, GitHub is down, the disk is full: none of them may bother someone who is converting files.
            Status = "WorksThere couldn't get updates. Check your internet connection, or try again later.";
        }
        finally
        {
            IsChecking = false;
        }
    }

    private bool CanCheck => !IsChecking && Ready is null;

    private void SetReady(string version)
    {
        Ready = version;
        Status = ReadyNote;
    }

    [RelayCommand]
    private void RestartNow()
    {
        _opensAgain = true;
        CloseRequested?.Invoke();
    }

    /// <summary>Called once the window has closed.</summary>
    public void Closed()
    {
        if (Ready is not null)
            updates?.InstallAfterClosing(_opensAgain);
    }
}
