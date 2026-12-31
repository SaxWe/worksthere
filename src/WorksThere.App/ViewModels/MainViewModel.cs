using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>Everything the main window shows and does, with nothing about how it looks.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Func<bool, bool>? _setExplorerMenu;
    private readonly Func<bool, Task<bool>>? _setMainMenu;
    private readonly string _picturesFolder;
    private readonly List<string> _arrivedWhileWorking = [];
    private CancellationTokenSource? _stop;
    private bool _isSampling;
    private Task _panelWork = Task.CompletedTask; // Panels that were closed but still have to stop.
    private CancellationTokenSource? _measuring;
    private readonly bool _isReady; // False while the saved choices are being read.
    private readonly CancellationTokenSource _closing = new();

    public ObservableCollection<FileItem> Files { get; } = [];
    public IReadOnlyList<DestinationCard> Destinations { get; }

    public string Version { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplace), nameof(ReplaceNote), nameof(SaveNote), nameof(CanRemoveSound), nameof(RemoveSoundNote))]
    public partial DestinationCard SelectedDestination { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetadataSummary), nameof(SaveNote))]
    public partial bool RemoveMetadata { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReplaceNote), nameof(SaveNote))]
    public partial bool ReplaceOriginals { get; set; }

    [ObservableProperty]
    public partial bool ShowsMetadataOptions { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetadataSummary))]
    public partial bool RemoveLocation { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetadataSummary))]
    public partial bool RemoveDate { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetadataSummary))]
    public partial bool RemoveCamera { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetadataSummary))]
    public partial bool RemoveNames { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ConvertCommand), nameof(CancelCommand), nameof(ClearCommand), nameof(RemoveCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(OpenTrimCommand), nameof(OpenCropCommand), nameof(CropAnywayCommand), nameof(OpenTurnCommand), nameof(OpenPreviewCommand), nameof(RenameCommand), nameof(UseUsualFolderCommand))]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial bool ShowsSettings { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsGeneral))]
    public partial bool ShowsAbout { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsGeneral))]
    public partial bool ShowsSystem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsGeneral))]
    public partial bool ShowsAppearance { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsGeneral))]
    public partial bool ShowsFeedback { get; private set; }

    public bool ShowsGeneral => !ShowsAbout && !ShowsSystem && !ShowsAppearance && !ShowsFeedback;

    public AppearanceViewModel Appearance { get; }
    public UpdatesViewModel Updates { get; }
    public FeedbackViewModel Feedback { get; }

    public bool IsIdle => !IsWorking;
    public bool HasFiles => Files.Count > 0;
    public string ConvertLabel => NextBatch() is { Count: > 0 } batch
        ? "Convert " + CountOf(batch.Count).Replace("f", "F")
        : "Convert";

    private static string CountOf(int files) => files == 1 ? "1 file" : $"{files} files";

    /// <param name="setExplorerMenu">Adds or removes the right-click entry and says if that worked. Null hides the choice.</param>
    /// <param name="setMainMenu">Moves the entry to the main menu of Windows 11, or takes it away, and says if it's there now.</param>
    /// <param name="updates">Null hides the choices about updates.</param>
    /// <param name="isFromStore">Whether the Microsoft Store takes care of updates.</param>
    /// <param name="picturesFolder">Used instead of Pictures\WorksThere by the tests.</param>
    public MainViewModel(
        AppSettings settings, Func<bool, bool>? setExplorerMenu = null, string? picturesFolder = null, IUpdates? updates = null,
        Func<bool, Task<bool>>? setMainMenu = null, bool isFromStore = false)
    {
        _picturesFolder = picturesFolder ?? FileSaver.PicturesFolder;
        _settings = settings;
        Appearance = new(settings);
        Updates = new(settings, updates, isFromStore);
        Version = "Version " + (updates?.Version ?? Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));
        Feedback = new(Version);
        Destinations = [.. Destination.All.Select(d => new DestinationCard(d, settings, DestinationSettingsChanged))];
        RemoveLocation = settings.MetadataKinds.HasFlag(MetadataKinds.Location);
        RemoveDate = settings.MetadataKinds.HasFlag(MetadataKinds.DateTaken);
        RemoveCamera = settings.MetadataKinds.HasFlag(MetadataKinds.Camera);
        RemoveNames = settings.MetadataKinds.HasFlag(MetadataKinds.NamesAndNotes);
        RemoveMetadata = settings.RemoveMetadata;
        ReplaceOriginals = settings.ReplaceOriginals;
        SelectedDestination = Destinations.Single(d => d.Kind == settings.Destination);
        _isReady = true;
        _setExplorerMenu = setExplorerMenu;
        _setMainMenu = setMainMenu;
        if (settings.ExplorerMenu)
            SetMainMenu();
        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(HasVideos));
            foreach (var card in Destinations)
                card.ShowFormatsFor(Files.Select(f => f.Path));
            ClearCommand.NotifyCanExecuteChanged();
            RefreshConvert();
        };
    }

    public bool UsesFullNames
    {
        get => _settings.NameStyle == NameStyle.Full;
        set => ChooseNames(value, NameStyle.Full);
    }

    public bool UsesShortNames
    {
        get => _settings.NameStyle == NameStyle.Short;
        set => ChooseNames(value, NameStyle.Short);
    }

    public bool UsesOriginalNames
    {
        get => _settings.NameStyle == NameStyle.Original;
        set => ChooseNames(value, NameStyle.Original);
    }

    public bool SavesToOriginalFolder
    {
        get => !_settings.SaveToPictures;
        set => ChooseFolder(value, false);
    }

    public bool SavesToPictures
    {
        get => _settings.SaveToPictures;
        set => ChooseFolder(value, true);
    }

    public string PicturesFolder => _picturesFolder;

    public string SaveNote => (Options.Replaces
        ? "Replace the Original is ticked, so originals go to the Recycle Bin and new files take their place. "
            + "If an original can't be replaced, it stays."
        : SavesToPictures
        ? "New files are saved in Pictures, in the WorksThere folder. The originals never change."
        : "New files are saved next to the originals, which never change.")
        + (Files.Any(f => f is { ShowsFolder: true, HasOwnFolder: true }) ? " A file with its own folder is saved there instead." : "")
        + (!SavesToPictures && Files.Any(f => f is { UsualFolder: not null, HasOwnFolder: false } && f.FolderToUse is not null)
            ? " Pasted pictures are saved in Pictures, in the WorksThere folder." : "") + " Nothing leaves this PC.";

    private void ChooseFolder(bool chosen, bool pictures)
    {
        if (!chosen || _settings.SaveToPictures == pictures)
            return;
        _settings.SaveToPictures = pictures;
        _settings.Save();
        OnPropertyChanged(nameof(SavesToOriginalFolder));
        OnPropertyChanged(nameof(SavesToPictures));
        OnPropertyChanged(nameof(SaveNote));
        ResetFiles();
    }

    public bool ChoosesFolders
    {
        get => _settings.FolderPerFile;
        set
        {
            if (value == _settings.FolderPerFile)
                return;
            _settings.FolderPerFile = value;
            _settings.Save();
            OnPropertyChanged();
            // Without the line in the list, nobody could see that a file still goes somewhere else.
            foreach (var file in Files)
                file.SaveIn(null);
            FolderChanged();
        }
    }

    /// <summary>Saves the new file of one file in the list in another folder.</summary>
    public void ChooseFolder(FileItem file, string folder)
    {
        if (IsWorking || !ChoosesFolders || !Files.Contains(file))
            return;
        file.SaveIn(folder);
        FolderChanged();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void UseUsualFolder(FileItem file)
    {
        file.SaveIn(null);
        FolderChanged();
    }

    private void FolderChanged()
    {
        Notice = null;
        RefreshConvert();
    }

    public bool HasExplorerMenu => _setExplorerMenu is not null && OperatingSystem.IsWindows();

    [ObservableProperty]
    public partial bool ExplorerMenuFailed { get; private set; }

    public bool UsesExplorerMenu
    {
        get => _settings.ExplorerMenu;
        set
        {
            if (value == _settings.ExplorerMenu || _setExplorerMenu is null)
                return;
            ExplorerMenuFailed = !_setExplorerMenu(value);
            if (!ExplorerMenuFailed)
            {
                _settings.ExplorerMenu = value;
                _settings.Save();
                SetMainMenu();
            }
            OnPropertyChanged();
        }
    }

    /// <summary>Finishes when Windows has made the latest change to its menu.</summary>
    public Task MainMenuWork { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExplorerMenuNote))]
    public partial bool IsInMainMenu { get; private set; }

    public string ExplorerMenuNote => IsInMainMenu
        ? "It's in the main right-click menu."
        : "On Windows 11, it's under “Show more options”.";

    /// <summary>Moving the entry takes Windows a few seconds, so that happens one change at a time in the background.</summary>
    private void SetMainMenu()
    {
        if (_setMainMenu is not null)
            MainMenuWork = MoveAsync(MainMenuWork);

        async Task MoveAsync(Task before)
        {
            await before;
            IsInMainMenu = await _setMainMenu!(_settings.ExplorerMenu);
        }
    }

    private void ChooseNames(bool chosen, NameStyle style)
    {
        // Radio buttons also report when they're switched off. Only the new choice matters.
        if (!chosen || _settings.NameStyle == style)
            return;
        _settings.NameStyle = style;
        _settings.Save();
        OnPropertyChanged(nameof(UsesFullNames));
        OnPropertyChanged(nameof(UsesShortNames));
        OnPropertyChanged(nameof(UsesOriginalNames));
        ResetFiles();
    }

    private BatchOptions Options => new BatchOptions(
        SelectedDestination.Destination,
        SelectedDestination.LimitBytes,
        SelectedDestination.PickedFormat,
        RemoveMetadata ? ChosenMetadata : MetadataKinds.None,
        _settings.NameStyle,
        _settings.SaveToPictures ? _picturesFolder : null,
        SelectedDestination.PickedQuality,
        null,
        SelectedDestination.PickedVideoFormat,
        SelectedDestination.PickedBorder,
        SelectedDestination.Zip,
        SelectedDestination.PickedResolution,
        SelectedDestination.PickedEncoding,
        SelectedDestination.PickedFrameRate,
        SelectedDestination.PickedVideoRate,
        SelectedDestination.PickedPdf,
        SelectedDestination.PickedSoundFormat,
        SelectedDestination.PickedSheetFormat,
        SelectedDestination.PickedTextFormat,
        ReplaceOriginals,
        SelectedDestination.KeepsPhotoFormat,
        SelectedDestination.KeepsVideoFormat,
        RemoveSound);

    /// <summary>
    /// Looks at files one at a time in the background, so the window stays quick. Measuring
    /// videos comes last, because it takes longest.
    /// </summary>
    private async Task SampleFilesAsync()
    {
        if (_isSampling)
            return;
        _isSampling = true;
        while (!IsWorking && !_closing.IsCancellationRequested)
        {
            var options = Options;
            if (Files.FirstOrDefault(f => !f.WasSampled) is { } file)
            {
                file.WasSampled = true;
                file.Sample = await InBackground(cancel => FileSample.Take(file.Path, cancel));
            }
            else if (Files.FirstOrDefault(f => NeedsMeasuring(f, options)) is { Sample: { } sample })
            {
                using var stop = _measuring = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                await InBackground(_ =>
                {
                    sample.Measure(options, stop.Token);
                    return sample;
                });
                _measuring = null;
            }
            else
            {
                break;
            }
            ShowEstimates();
        }
        _isSampling = false;
    }

    private async Task<FileSample?> InBackground(Func<CancellationToken, FileSample?> work) => await Task.Run(() =>
    {
        try
        {
            return work(_closing.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    });

    private static bool NeedsMeasuring(FileItem file, BatchOptions options) =>
        file is { State: FileState.Waiting, TrimProblem: false, Sample: { } sample }
        && sample.NeedsMeasuring(options)
        && sample.EstimateFor(options, 1, file.Fix, file.Trim, file.Crop, file.Turn) is null;

    private void ShowEstimates()
    {
        if (IsWorking)
            return;
        var options = Options;
        var combined = Files.Count(f => options.Combines(f.Path));
        var firstCombined = Files.FirstOrDefault(f => options.Combines(f.Path));
        foreach (var file in Files)
        {
            file.CanMove = combined > 1 && options.Combines(file.Path);
            var isCutOff = file.Sample is { } sample && !sample.Matches(options, file.Turn);
            var shape = file.Sample?.ShapeToOffer(options, file.Turn);
            file.AskForFix(isCutOff, shape, SelectedDestination.PickedFix, SelectedDestination.FixNote(isCutOff, shape));
            var estimate = file.TrimProblem ? null : file.Sample?.EstimateFor(options, Files.Count, file.Fix, file.Trim, file.Crop, file.Turn);
            // A file that already works stays in its own folder, unless it gets a new name.
            var isApart = !options.Zip && !options.Combines(file.Path);
            var stays = isApart && (options.Replaces || (estimate is { Unchanged: true } && !file.IsRenamed));
            file.ShowFolder(ChoosesFolders && (isApart || file == (options.Zip ? Files[0] : firstCombined)), stays ? null : options.SaveFolder);
            file.Expect(
                estimate,
                isComing: !file.WasSampled || (file.Sample is not null && NeedsMeasuring(file, options)),
                options.ProblemWith(file.Path) ?? file.Sample?.MissingAppFor(options)?.Message,
                file.Sample?.MissingAppFor(options)?.Link);
        }
        OnPropertyChanged(nameof(SaveNote));
    }

    /// <summary>Looks again at files that need another app, in case it was installed while this window was behind others.</summary>
    public void LookForApps()
    {
        if (IsWorking || Files.Where(f => f is { State: FileState.Waiting, Sample.MissesApp: true }).ToList() is not { Count: > 0 } files)
            return;
        foreach (var file in files)
            file.WasSampled = false;
        _ = SampleFilesAsync();
    }

    private void RefreshConvert()
    {
        ShowEstimates();
        _ = SampleFilesAsync();
        OnPropertyChanged(nameof(ConvertLabel));
        ConvertCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// The files that still need converting with the current choices. A shared limit
    /// has to be divided again when files are added, so then it's all of them.
    /// </summary>
    private List<FileItem> NextBatch()
    {
        var unfinished = Files.Where(f => f.State != FileState.Done).ToList();
        return unfinished.Count > 0 && (SelectedDestination.Destination.LimitCoversAllFiles || SelectedDestination.Combine) ? [.. Files] : unfinished;
    }

    // A new choice means finished files need converting again.
    partial void OnSelectedDestinationChanged(DestinationCard value)
    {
        SaveChoices();
        ResetFiles();
    }

    private void SaveChoices()
    {
        if (!_isReady)
            return;
        _settings.Destination = SelectedDestination.Kind;
        _settings.RemoveMetadata = RemoveMetadata;
        _settings.ReplaceOriginals = ReplaceOriginals;
        if (ChosenMetadata != MetadataKinds.None)
            _settings.MetadataKinds = ChosenMetadata;
        _settings.Save();
    }

    public bool ResetsWhenClosed
    {
        get => _settings.ResetWhenClosed;
        set
        {
            if (value == _settings.ResetWhenClosed)
                return;
            _settings.ResetWhenClosed = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Whoever changes a card's settings wants to use it, so that picks the card too.</summary>
    private void DestinationSettingsChanged(DestinationCard card)
    {
        if (card == SelectedDestination)
        {
            OnPropertyChanged(nameof(CanReplace));
            OnPropertyChanged(nameof(CanRemoveSound));
            OnPropertyChanged(nameof(RemoveSoundNote));
            OnPropertyChanged(nameof(ReplaceNote));
            OnPropertyChanged(nameof(SaveNote));
            ResetFiles();
        }
        else
            SelectedDestination = card;
    }

    partial void OnRemoveLocationChanged(bool value) => MetadataChoiceChanged();
    partial void OnRemoveDateChanged(bool value) => MetadataChoiceChanged();
    partial void OnRemoveCameraChanged(bool value) => MetadataChoiceChanged();
    partial void OnRemoveNamesChanged(bool value) => MetadataChoiceChanged();

    partial void OnRemoveMetadataChanged(bool value)
    {
        // Ticking it with nothing chosen would do nothing, so go back to removing everything.
        if (value && ChosenMetadata == MetadataKinds.None)
            RemoveLocation = RemoveDate = RemoveCamera = RemoveNames = true;
        SaveChoices();
        ResetFiles();
    }

    partial void OnReplaceOriginalsChanged(bool value)
    {
        SaveChoices();
        ResetFiles();
    }

    /// <summary>Whether videos are saved without sound. Not remembered, or a later video could lose its sound without anyone noticing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveSoundNote))]
    public partial bool RemoveSound { get; set; }

    partial void OnRemoveSoundChanged(bool value) => ResetFiles();

    public bool HasVideos => Files.Any(f => f.IsVideo);

    /// <summary>False when the videos become only sound, or something that never has any.</summary>
    public bool CanRemoveSound => !SelectedDestination.Destination.MakesStickers
        && SelectedDestination.PickedVideoFormat != VideoFormat.Gif && !SelectedDestination.PickedVideoFormat.IsSound();

    public string? RemoveSoundNote =>
        SelectedDestination.PickedVideoFormat.IsSound() ? "Only the sound of these videos is saved, so it stays."
        : !CanRemoveSound ? "These videos are saved without sound anyway."
        : RemoveSound ? "Videos are saved without any sound." : null;

    /// <summary>False when the new files go in a zip, which can't take the place of a file.</summary>
    public bool CanReplace => !SelectedDestination.Zip;

    public string? ReplaceNote =>
        !CanReplace ? "With Zip Files ticked, the originals stay where they are."
        : !ReplaceOriginals ? null
        : "The original goes to the Recycle Bin, and the new file gets its name."
            + (SelectedDestination.Combine ? " Files that go into the combined PDF keep their originals." : "")
            + (Options.CanLowerQuality ? " With these settings, the new file can be lower quality." : "");

    private void MetadataChoiceChanged()
    {
        if (ChosenMetadata == MetadataKinds.None)
            RemoveMetadata = false;
        SaveChoices();
        ResetFiles();
    }

    private MetadataKinds ChosenMetadata =>
        (RemoveLocation ? MetadataKinds.Location : 0)
        | (RemoveDate ? MetadataKinds.DateTaken : 0)
        | (RemoveCamera ? MetadataKinds.Camera : 0)
        | (RemoveNames ? MetadataKinds.NamesAndNotes : 0);

    /// <summary>Says what goes, so a partial choice is clear while the options are closed.</summary>
    public string MetadataSummary
    {
        get
        {
            if (!RemoveMetadata)
                return "Hidden details, such as where a photo was taken.";
            if (ChosenMetadata == MetadataKinds.All)
                return "Removes every hidden detail, such as location, date and camera.";
            string[] parts =
            [
                .. RemoveLocation ? ["location"] : Array.Empty<string>(),
                .. RemoveDate ? ["date taken"] : Array.Empty<string>(),
                .. RemoveCamera ? ["camera details"] : Array.Empty<string>(),
                .. RemoveNames ? ["names and notes"] : Array.Empty<string>(),
            ];
            return $"Removes {string.Join(", ", parts)}, plus editing data that can repeat them.";
        }
    }

    [RelayCommand]
    private void ToggleMetadataOptions() => ShowsMetadataOptions = !ShowsMetadataOptions;

    private void ResetFiles()
    {
        if (IsWorking || !_isReady)
            return;
        foreach (var file in Files)
            file.Reset();
        Notice = null;
        RefreshConvert();
    }

    private void NameChanged()
    {
        Notice = null;
        RefreshConvert();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Rename(FileItem file)
    {
        FinishNaming();
        file.StartNaming();
    }

    /// <summary>Keeps a name that is still being typed.</summary>
    public void FinishNaming()
    {
        foreach (var file in Files.Where(f => f.IsNaming).ToList())
            file.FinishNaming();
    }

    /// <summary>Adds photos sent from File Explorer. During a conversion they wait for it to finish.</summary>
    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        ShowsSettings = false;
        ClosePanel();
        if (IsWorking)
            _arrivedWhileWorking.AddRange(paths);
        else if (paths.Count > 0)
            await AddPathsAsync(paths);
    }

    /// <summary>Adds files, and the photos and videos inside folders.</summary>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        if (IsWorking)
            return;

        var (found, skipped) = await Task.Run(() => FindFiles(paths.ToList()));
        if (IsWorking) // Convert was pressed in the meantime.
        {
            _arrivedWhileWorking.AddRange(found);
            return;
        }

        var known = Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in found.Where(known.Add))
            Files.Add(new FileItem(file, ResetFiles, OpenCrop, NameChanged) { UsualFolder = IsPasted(file) ? _picturesFolder : null });

        Notice = skipped switch
        {
            0 => null,
            1 => "Skipped 1 file. WorksThere can't open that kind.",
            _ => $"Skipped {skipped} files that WorksThere can't open.",
        };
    }

    private string? _pasted; // The temporary folder for pictures that were pasted.

    private bool IsPasted(string path) => _pasted is not null && Path.GetDirectoryName(path) == _pasted;

    /// <summary>Files or pictures can be pasted while the list is on screen. During a conversion they wait for it to finish.</summary>
    public bool CanPaste => !ShowsSettings && TrimPanel is null && CropPanel is null && TurnPanel is null && PreviewPanel is null;

    /// <summary>Adds a picture that isn't a file yet, such as a screenshot.</summary>
    /// <param name="save">Writes it to this path as a PNG.</param>
    public async Task PasteAsync(Action<string> save)
    {
        string path;
        try
        {
            path = await Task.Run(() =>
            {
                _pasted ??= Directory.CreateTempSubdirectory(PastedFolder).FullName;
                var name = $"Pasted {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
                var file = Path.Combine(_pasted, name + ".png");
                for (var number = 2; File.Exists(file); number++)
                    file = Path.Combine(_pasted, $"{name} ({number}).png");
                save(file);
                return file;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = "The picture couldn't be pasted. " + e.Message;
            return;
        }
        await OpenPathsAsync([path]);
    }

    public void NothingToPaste() => Notice = "There are no files or pictures to paste.";

    public void ClipboardIsBusy() => Notice = "Another program is using the clipboard. Try again.";

    private const string PastedFolder = "worksthere-pasted-";

    /// <summary>Pasted pictures can be private, so none stay behind. That includes ones from a time the PC was turned off.</summary>
    public void DeletePasted()
    {
        try
        {
            foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), PastedFolder + "*"))
                if (folder == _pasted || Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1))
                    Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next time gets them.
        }
        _pasted = null;
    }

    /// <summary>What to put on the clipboard for a finished file: the file, or everything in the folder with its pages.</summary>
    public IReadOnlyList<string> PathsToCopy(FileItem file)
    {
        if (file.OutputPath is { } path)
        {
            if (File.Exists(path))
                return [path];
            if (Directory.Exists(path))
                return [.. Directory.GetFileSystemEntries(path).Order(StringComparer.CurrentCultureIgnoreCase)];
        }
        Notice = "That file has been moved or deleted.";
        return [];
    }

    public void ShowCopied(FileItem copied)
    {
        foreach (var file in Files)
            file.IsCopied = file == copied;
    }

    private static (List<string> Found, int Skipped) FindFiles(IReadOnlyList<string> paths)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var found = new List<string>();
        var skipped = 0;
        foreach (var path in paths)
        {
            var files = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", options).Order(StringComparer.CurrentCultureIgnoreCase)
                : (IEnumerable<string>)[path];
            foreach (var file in files)
            {
                if (FileKinds.Of(file) is not null)
                    found.Add(Path.GetFullPath(file));
                else
                    skipped++;
            }
        }
        return (found, skipped);
    }

    private bool CanConvert() => !IsWorking && NextBatch() is { Count: > 0 } batch && !batch.Any(f => f.TrimProblem);

    [RelayCommand(CanExecute = nameof(CanConvert))]
    private async Task ConvertAsync()
    {
        FinishNaming();
        var batch = NextBatch();
        var options = Options;
        foreach (var file in batch)
            file.Reset();
        Notice = null;
        Progress = 0;
        IsWorking = true;
        _measuring?.Cancel(); // Leaves the PC's power for converting.
        using var stop = _stop = new CancellationTokenSource();
        try
        {
            // Windows doesn't replace a file while the app itself is still looking at it.
            while (options.Replaces && (_isSampling || !_panelWork.IsCompleted))
                await Task.Delay(20);
            var paths = batch.Select(f => f.Path).ToList();
            // A file that wasn't looked at yet gets what the destination says, or a quick press would skip the crop.
            var fixes = batch.Select(f => f.Sample is null ? SelectedDestination.PickedFix : f.Fix).ToList();
            var trims = batch.Select(f => f.Trim).ToList();
            var crops = batch.Select(f => f.Crop).ToList();
            var names = batch.Select(f => f.NewName).ToList();
            var folders = batch.Select(f => f.FolderToUse).ToList();
            var turns = batch.Select(f => f.Turn).ToList();

            // Large files take longer, so they count for more of the total.
            var work = batch.Select(f => f.Length is > 0 and { } length ? (double)length : 1).ToList();
            var all = work.Sum();
            double done = 0;
            var needsPictures = batch.Any(f => f is { UsualFolder: not null, SaveFolder: null });
            var zip = await Task.Run(() =>
            {
                if (needsPictures)
                    TryCreate(_picturesFolder);
                return BatchConverter.Run(
                paths,
                options,
                i => Dispatcher.UIThread.Post(batch[i].Start),
                (i, result) => Dispatcher.UIThread.Post(() =>
                {
                    batch[i].Finish(result);
                    done += work[i];
                    Progress = 100 * done / all;
                }),
                stop.Token,
                (i, share) => Dispatcher.UIThread.Post(() =>
                {
                    // A second try starts over, but the bars never go back.
                    if (!batch[i].IsWorking || 100 * share <= batch[i].Progress)
                        return;
                    batch[i].Progress = 100 * share;
                    Progress = 100 * (done + work[i] * share) / all;
                }),
                fixes,
                trims,
                crops,
                names,
                folders,
                turns);
            });
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Notice = Summarize(batch, zip);
                foreach (var file in batch.Where(f => zip is not null && f is { IsFailed: false, OutputPath: null }))
                    file.PutIn(zip!);
            }, DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var file in batch.Where(f => f.IsWorking || (f.OutputPath is null && (options.Zip || options.Combines(f.Path)))))
                    file.Reset();
                Notice = options.Zip ? "Cancelled. No zip was made."
                    : options.Pdf is { Combine: true } ? "Cancelled. No PDF was made."
                    : "Cancelled. Files that were already finished are kept.";
            }, DispatcherPriority.Background);
        }
        finally
        {
            _stop = null;
            IsWorking = false;
            RefreshConvert();
        }

        if (_arrivedWhileWorking.Count > 0)
        {
            List<string> arrived = [.. _arrivedWhileWorking];
            _arrivedWhileWorking.Clear();
            await AddPathsAsync(arrived);
        }
    }

    /// <summary>The converter only makes the folder from Settings itself. It says what's wrong if this one isn't there.</summary>
    private static void TryCreate(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Summarize(IReadOnlyList<FileItem> batch, ConversionResult? zip)
    {
        if (zip is { Outcome: Outcome.Failed })
            return zip.Message!;
        var failed = batch.Count(f => f.IsFailed);
        var done = batch.Count - failed;
        // Videos don't go in a combined PDF.
        var apart = zip is null ? 0 : batch.Count(f => !f.IsFailed && f.OutputPath is not null);
        var failures = failed == 0 ? "" : $" {failed} couldn't be converted.";
        if (zip is not null)
            return CountOf(done - apart) + (done - apart == 1 ? " is ready" : " are ready") + $" in {Path.GetFileName(zip.OutputPath)}, {Sizes.Describe(zip.OutputBytes)}"
                + (zip.Message is { } note ? ". " + note.TrimEnd('.') : "")
                + (apart == 0 ? "" : $". {CountOf(apart)} saved apart") + "." + failures;
        if (done == 0)
            return failed == 1 ? "The file couldn't be converted." : "None of the files could be converted.";
        // Someone who looks for a new file has to know when there is none.
        var kept = batch.Count(f => f.KeptOriginal);
        var converted = done == kept ? "" : CountOf(done - kept) + " converted. ";
        var unchanged = (kept, converted) switch
        {
            (0, _) => "",
            (1, "") => "This file already works, so use the original.",
            (_, "") => $"These {kept} files already work, so use the originals.",
            (1, _) => "1 already works, so use the original.",
            _ => $"{kept} already work, so use the originals.",
        };
        return (converted + unchanged).TrimEnd() + failures;
    }

    [RelayCommand(CanExecute = nameof(IsWorking))]
    private void Cancel() => _stop?.Cancel();

    /// <summary>Stops everything, so nothing half-made or still running is left when the window closes.</summary>
    public async Task FinishAsync()
    {
        ClosePanel();
        _closing.Cancel();
        Cancel();
        while (IsWorking || _isSampling)
            await Task.Delay(20);
        await _panelWork;
    }

    public bool IsBusy => IsWorking || _isSampling || TrimPanel is not null || CropPanel is not null || TurnPanel is not null || PreviewPanel is not null || !_panelWork.IsCompleted;

    private bool CanClear() => !IsWorking && Files.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        Files.Clear();
        Notice = null;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Remove(FileItem file)
    {
        Files.Remove(file);
        Notice = null;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void MoveUp(FileItem file) => Move(file, -1);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void MoveDown(FileItem file) => Move(file, 1);

    private void Move(FileItem file, int steps)
    {
        var from = Files.IndexOf(file);
        if (from + steps < 0 || from + steps >= Files.Count)
            return;
        Files.Move(from, from + steps);
        ResetFiles();
    }

    [ObservableProperty]
    public partial TrimViewModel? TrimPanel { get; private set; }

    [ObservableProperty]
    public partial CropViewModel? CropPanel { get; private set; }

    [ObservableProperty]
    public partial TurnViewModel? TurnPanel { get; private set; }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void OpenTurn(FileItem file)
    {
        if (!file.CanTurn)
            return;
        ClosePanel();
        TurnPanel = new(file);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void OpenCrop(FileItem file)
    {
        if (!file.CanPlaceCrop || file.WantedShape is not { } shape)
            return;
        ClosePanel();
        CropPanel = new(file, shape);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void CropAnyway(FileItem file) => file.CropAnyway();

    [ObservableProperty]
    public partial PreviewViewModel? PreviewPanel { get; private set; }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void OpenTrim(FileItem file)
    {
        if (file.Sample?.Duration is null)
            return;
        ClosePanel();
        TrimPanel = new(file);
    }

    [RelayCommand]
    private void ClearTrim()
    {
        if (TrimPanel is { } panel)
            panel.File.TrimStart = panel.File.TrimEnd = "";
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void OpenPreview(FileItem file)
    {
        if (file.TrimProblem)
            return;
        ClosePanel();
        PreviewPanel = new(file, Options, Files.Count, SelectedDestination.PreviewText);
    }

    [RelayCommand]
    private void ClosePanel()
    {
        TrimPanel?.Dispose();
        CropPanel?.Dispose();
        TurnPanel?.Dispose();
        PreviewPanel?.Dispose();
        _panelWork = Task.WhenAll(_panelWork, TrimPanel?.Loading ?? Task.CompletedTask, CropPanel?.Loading ?? Task.CompletedTask,
            TurnPanel?.Loading ?? Task.CompletedTask, PreviewPanel?.Loading ?? Task.CompletedTask);
        TrimPanel = null;
        CropPanel = null;
        TurnPanel = null;
        PreviewPanel = null;
    }

    [RelayCommand]
    private void OpenSettings()
    {
        ShowGeneral();
        ShowsSettings = true;
    }

    [RelayCommand]
    private void CloseSettings() => ShowsSettings = false;

    [RelayCommand]
    private void ShowGeneral() => (ShowsAppearance, ShowsSystem, ShowsFeedback, ShowsAbout) = (false, false, false, false);

    [RelayCommand]
    private void ShowAppearance() => (ShowsAppearance, ShowsSystem, ShowsFeedback, ShowsAbout) = (true, false, false, false);

    [RelayCommand]
    private void ShowSystem() => (ShowsAppearance, ShowsSystem, ShowsFeedback, ShowsAbout) = (false, true, false, false);

    [RelayCommand]
    private void ShowFeedback()
    {
        (ShowsAppearance, ShowsSystem, ShowsFeedback, ShowsAbout) = (false, false, true, false);
        Feedback.Refresh();
    }

    [RelayCommand]
    private void ShowAbout() => (ShowsAppearance, ShowsSystem, ShowsFeedback, ShowsAbout) = (false, false, false, true);

    /// <summary>Opens the page that helps with a failed file, in the browser. Only when the person presses its button.</summary>
    [RelayCommand]
    private void OpenLink(FileItem file)
    {
        if (file.Link is { } link && !Links.Open(link))
            Notice = $"Windows couldn't open the page. The address is {link}";
    }

    /// <summary>Opens File Explorer with the finished photo selected.</summary>
    [RelayCommand]
    private void ShowInFolder(FileItem file)
    {
        if (file.OutputPath is not { } path)
            return;
        if (!File.Exists(path))
        {
            Notice = "That file has been moved or deleted.";
            return;
        }

        // The full path, or Windows could start another explorer.exe that is in the folder the app was opened from.
        // Explorer needs quotes around the path only, so this can't use ArgumentList.
        // Windows doesn't allow quotes in file names.
        using var _ = OperatingSystem.IsWindows()
            ? Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"")
            : Process.Start(new ProcessStartInfo(Path.GetDirectoryName(path)!) { UseShellExecute = true });
    }
}
