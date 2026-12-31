using CommunityToolkit.Mvvm.ComponentModel;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

public enum FileState
{
    Waiting,
    Working,
    Done,
    Failed,
}

/// <summary>One row in the file list.</summary>
public sealed partial class FileItem(string path, Action? choiceChanged = null, Action<FileItem>? cropChosen = null, Action? nameChanged = null) : ObservableObject
{
    private static readonly (ShapeFix Fix, string Name)[] Fixes =
        [(ShapeFix.LeaveAsIs, "Leave As Is"), (ShapeFix.Crop, "Crop"), (ShapeFix.AddBorders, "Add Borders")];

    /// <summary>The file to convert. After replacing it, that's the new file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameTip))]
    public partial string Path { get; private set; } = path;
    public bool IsVideo { get; } = FileKinds.Of(path) == FileKind.Video;
    public bool IsSound { get; } = FileKinds.Of(path) == FileKind.Sound;

    /// <summary>True for files that take a while and can be trimmed.</summary>
    public bool HasLength => IsVideo || IsSound;
    public bool CanPreview => !IsFailed && (FileKinds.Of(Path) is FileKind.Photo or FileKind.Video or FileKind.Pdf);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownName), nameof(RenamedFrom))]
    public partial string Name { get; private set; } = System.IO.Path.GetFileName(path);

    /// <summary>What the person wants the new file to be called, without extension. Null for the usual name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownName), nameof(IsRenamed), nameof(RenamedFrom))]
    public partial string? NewName { get; private set; }

    public string ShownName => NewName ?? Name;
    public bool IsRenamed => NewName is not null;
    public string RenamedFrom => $"New name for {Name}";
    public string NameTip => $"{Path}\nClick to name the new file.";

    [ObservableProperty]
    public partial bool IsNaming { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    public partial string? TypedName { get; set; } = "";

    public bool NameProblem => FileNames.HasForbidden(TypedName ?? "");

    public void StartNaming()
    {
        TypedName = NewName ?? System.IO.Path.GetFileNameWithoutExtension(Name);
        IsNaming = true;
    }

    /// <summary>Uses what was typed. An empty box, or the original's name, brings back the usual name.</summary>
    public void FinishNaming()
    {
        if (!IsNaming)
            return;
        IsNaming = false;
        var name = FileNames.Clean(TypedName);
        if (name == System.IO.Path.GetFileNameWithoutExtension(Name))
            name = null;
        if (name == NewName)
            return;
        NewName = name;
        Reset(); // A finished file needs saving again, but only this one.
        nameChanged?.Invoke();
    }

    public void CancelNaming() => IsNaming = false;

    /// <summary>The folder picked for this file's new file, or null for the usual one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnFolder))]
    public partial string? SaveFolder { get; private set; }

    public bool HasOwnFolder => SaveFolder is not null;

    /// <summary>
    /// Where the new file goes when nobody chose a folder, or null for the one from Settings. A pasted picture has one,
    /// because its original is only a temporary file.
    /// </summary>
    public string? UsualFolder { get; init; }

    /// <summary>The folder for the new file, or null for the one from Settings.</summary>
    public string? FolderToUse => SaveFolder ?? (_isMade ? null : UsualFolder);
    private bool _isMade; // The new file took the place of a pasted one, so it has a folder of its own.

    /// <summary>False when the choice is off, or when this file goes in the zip or PDF of another one.</summary>
    [ObservableProperty]
    public partial bool ShowsFolder { get; private set; }

    /// <summary>Where the new file goes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderTip))]
    public partial string FolderText { get; private set; } = "";

    public string FolderTip => $"{FolderText}\nClick to choose another folder.";

    /// <param name="usual">The folder from Settings, or null for the original's.</param>
    public void ShowFolder(bool isShown, string? usual)
    {
        ShowsFolder = isShown;
        FolderText = FolderToUse ?? usual ?? System.IO.Path.GetDirectoryName(Path) ?? "";
    }

    /// <summary>Saves this file somewhere else, or in the usual folder with null. A finished file needs saving again.</summary>
    public void SaveIn(string? folder)
    {
        if (folder == SaveFolder)
            return;
        SaveFolder = folder;
        Reset();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed), nameof(HasProblem), nameof(CanPreview), nameof(IsWorking), nameof(CanShow), nameof(CanTrim), nameof(CanTurn))]
    public partial FileState State { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = Describe(LengthOf(path), null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow), nameof(CanTrim), nameof(CanTurn))]
    public partial string? OutputPath { get; private set; }

    /// <summary>True for a finished file that already worked, so there is no new one.</summary>
    public bool KeptOriginal { get; private set; }

    /// <summary>Technical facts about a failure, ready to copy and send.</summary>
    [ObservableProperty]
    public partial string? Details { get; private set; }

    /// <summary>A page that helps with a failure, such as where to get LibreOffice.</summary>
    [ObservableProperty]
    public partial string? Link { get; private set; }

    [ObservableProperty]
    public partial string CopyText { get; private set; } = "Copy Details";

    /// <summary>Everything to paste in a message, or null when there is nothing to tell.</summary>
    public string? Report(string version) =>
        Details is null ? null : $"WorksThere {version}, {Environment.OSVersion.VersionString}\n{Status}\n{Details}";

    public void ShowCopied() => CopyText = "Copied";

    /// <summary>Whether the finished file is what was copied last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyFileText))]
    public partial bool IsCopied { get; set; }

    public string CopyFileText => IsCopied ? "Copied" : "Copy";

    /// <summary>From 0 to 100. Photos are too quick to have steps, so theirs just shows activity.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    /// <summary>True when this file has another shape than the picked one.</summary>
    [ObservableProperty]
    public partial bool NeedsFix { get; private set; }

    [ObservableProperty]
    public partial string FixNote { get; private set; } = "";

    // The site would crop this file, so saying that it already works there would be confusing.
    private bool _isCutOff;

    private ShapeFix _usualFix;
    private ShapeFix? _ownFix;

    /// <summary>What happens to this file's shape: its own choice if it has one, or else the destination's.</summary>
    public string FixName
    {
        get => NameOf(_ownFix ?? _usualFix);
        set
        {
            // A list briefly reports null while it's being built or closed.
            if (value is null || value == FixName)
                return;
            _ownFix = FixNamed(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanPlaceCrop));
            choiceChanged?.Invoke();
            if (CanPlaceCrop)
                cropChosen?.Invoke(this);
        }
    }

    public bool CanPlaceCrop => Fix == ShapeFix.Crop;

    /// <summary>The part of this file to keep, or null for the largest one in the middle.</summary>
    [ObservableProperty]
    public partial CropPlace? Crop { get; set; }

    partial void OnCropChanged(CropPlace? value) => choiceChanged?.Invoke();

    internal static IReadOnlyList<string> AllFixNames { get; } = [.. Fixes.Select(f => f.Name)];
    internal static string NameOf(ShapeFix fix) => Fixes.Single(f => f.Fix == fix).Name;
    internal static ShapeFix FixNamed(string name) => Fixes.Single(f => f.Name == name).Fix;

    public IReadOnlyList<string> FixNames => AllFixNames;
    public ShapeFix Fix => !NeedsFix ? ShapeFix.LeaveAsIs : ChoosesFix ? _ownFix ?? _usualFix : ShapeFix.Crop;

    /// <summary>False for a free crop, where nothing changes until the frame does.</summary>
    public bool ChoosesFix => WantedShape is not { IsFree: true };

    /// <summary>The shape this file gets when it's cropped, or null when there is nothing to do.</summary>
    public PictureShape? WantedShape { get; private set; }

    // Set when the person asked to crop a file that would also be fine as it is.
    private bool _wantsShape;

    /// <summary>True when cropping isn't needed, but would show the file larger there.</summary>
    [ObservableProperty]
    public partial bool CanCropAnyway { get; private set; }

    /// <summary>Crops this file to the shape that suits the destination best.</summary>
    public void CropAnyway()
    {
        if (!CanCropAnyway)
            return;
        (_wantsShape, _ownFix) = (true, ShapeFix.Crop);
        choiceChanged?.Invoke();
        OnPropertyChanged(nameof(FixName));
        cropChosen?.Invoke(this);
    }

    public void AskForFix(bool isCutOff, PictureShape? shape, ShapeFix usual, string note)
    {
        // That choice was for one shape. Another destination starts over.
        if (shape != WantedShape)
            _wantsShape = false;
        WantedShape = shape;
        _isCutOff = isCutOff && shape is not { IsFree: true };
        var isAsked = isCutOff || (shape is not null && (_wantsShape || usual != ShapeFix.LeaveAsIs));
        (NeedsFix, FixNote, CanCropAnyway) = (isAsked, note, shape is not null && !isAsked);
        if (usual != _usualFix)
        {
            _usualFix = usual;
            OnPropertyChanged(nameof(FixName));
        }
        OnPropertyChanged(nameof(ChoosesFix));
        OnPropertyChanged(nameof(CanPlaceCrop));
    }

    /// <summary>Finished files show their other buttons in the same place.</summary>
    public bool CanTurn => FileKinds.Of(Path) is FileKind.Photo or FileKind.Video && !CanShow && !IsFailed && Sample is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTurned), nameof(TurnText))]
    public partial Turn Turn { get; private set; }

    public bool IsTurned => Turn != Turn.None;
    public string TurnText => Turn switch { Turn.Right => "Rotated right", Turn.Left => "Rotated left", Turn.UpsideDown => "Rotated halfway", _ => "" };

    public void TurnRight() => TurnTo(Turn.ToTheRight());
    public void TurnLeft() => TurnTo(Turn.ToTheLeft());

    public void TurnTo(Turn turn)
    {
        if (turn == Turn)
            return;
        // A chosen crop keeps the same part of the picture as far as its shape allows.
        var crop = Crop;
        for (var at = Turn; at != turn && crop is not null; at = at.ToTheRight())
            crop = crop is { FreeHeight: { } height }
                ? new(1 - crop.CenterY, crop.CenterX, height, crop.Scale)
                : crop with { CenterX = 1 - crop.CenterY, CenterY = crop.CenterX };
        Turn = turn;
        Crop = crop;
        choiceChanged?.Invoke();
    }

    private bool _removesSound;

    /// <summary>Whether this video is saved without its sound.</summary>
    public bool RemovesSound
    {
        get => _removesSound;
        set
        {
            if (!SetProperty(ref _removesSound, value))
                return;
            Reset(); // A finished file needs converting again, but only this one.
            nameChanged?.Invoke();
        }
    }

    /// <summary>True for a video that has sound, and would keep it.</summary>
    [ObservableProperty]
    public partial bool CanRemoveSound { get; private set; }

    /// <param name="keepsSound">Whether videos have sound where they're going.</param>
    public void OfferSilence(bool keepsSound) => CanRemoveSound = keepsSound && Sample is { HasSoundToRemove: true };

    public bool IsPdf { get; } = FileKinds.Of(path) == FileKind.Pdf;

    /// <summary>True when the order matters, because this file becomes part of one PDF.</summary>
    [ObservableProperty]
    public partial bool CanMove { get; set; }

    /// <summary>Finished videos show their folder button in the same place.</summary>
    public bool CanTrim => HasLength && !CanShow && Sample?.Duration is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimProblem))]
    public partial string TrimStart { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimProblem))]
    public partial string TrimEnd { get; set; } = "";

    public bool IsTrimmed => HasLength && !(string.IsNullOrWhiteSpace(TrimStart) && string.IsNullOrWhiteSpace(TrimEnd));

    /// <summary>For example "Keeps 0:05 to 0:12".</summary>
    public string TrimText => $"Keeps {(string.IsNullOrWhiteSpace(TrimStart) ? "0:00" : TrimStart)} to {(string.IsNullOrWhiteSpace(TrimEnd) ? LengthText : TrimEnd)}";

    /// <summary>The video's length, shown as the end when none is typed.</summary>
    public string LengthText => Sample?.Duration is { } length ? Sizes.DescribeTime(length) : "End";

    public Trim? Trim => IsTrimmed ? new(Sizes.ParseTime(TrimStart), Sizes.ParseTime(TrimEnd)) : null;

    public bool TrimProblem => IsTrimmed
        && (IsUnreadable(TrimStart) || IsUnreadable(TrimEnd) || Trim!.In(Sample?.Duration ?? TimeSpan.MaxValue) is null);

    private static bool IsUnreadable(string? text) => !string.IsNullOrWhiteSpace(text) && Sizes.ParseTime(text) is null;

    partial void OnTrimStartChanged(string value) => TrimChanged();
    partial void OnTrimEndChanged(string value) => TrimChanged();

    private void TrimChanged()
    {
        OnPropertyChanged(nameof(IsTrimmed));
        OnPropertyChanged(nameof(TrimText));
        choiceChanged?.Invoke();
    }

    public bool IsWorking => State == FileState.Working;
    public bool IsFailed => State == FileState.Failed;

    /// <summary>True when converting failed, or is known to fail before trying.</summary>
    public bool HasProblem => IsFailed || _knownProblem;
    private bool _knownProblem;
    public bool CanShow => State == FileState.Done && OutputPath is not null;

    /// <summary>What a small part of the file says about its size after converting. Null until it's known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LengthText), nameof(CanTrim), nameof(CanTurn))]
    public partial FileSample? Sample { get; set; }

    public bool WasSampled { get; set; }

    public long? Length { get; private set; } = LengthOf(path);

    private static long? LengthOf(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Reset() => Set(FileState.Waiting, Describe(Length, null), null);

    /// <summary>Shows the size now and the size to expect, or why this file can't be converted.</summary>
    public void Expect(Estimate? estimate, bool isComing, string? problem = null, string? link = null)
    {
        if (State != FileState.Waiting)
            return;
        Status = problem ?? Describe(Length, estimate, _isCutOff) + (estimate is null && isComing ? " → calculating…" : "");
        Link = link;
        _knownProblem = problem is not null;
        OnPropertyChanged(nameof(HasProblem));
    }

    private static string Describe(long? length, Estimate? estimate, bool isCutOff = false) => (length, estimate) switch
    {
        (null, _) => "Ready",
        ({ } now, null) => Sizes.Describe(now),
        ({ } now, { Unchanged: true }) => Sizes.Describe(now) + (isCutOff ? ", right format and size" : ", already works there"),
        ({ } now, { } then) => $"{Sizes.Describe(now)} → about {Sizes.Describe(then.Bytes)}",
    };

    public void Start()
    {
        Progress = 0;
        Set(FileState.Working, "Converting…", null);
    }

    public void Finish(ConversionResult result)
    {
        if (result.Outcome == Outcome.Failed)
        {
            Set(FileState.Failed, result.Message ?? "Something went wrong.", null, result.Details, result.Link);
            return;
        }

        var status = result.Outcome == Outcome.AlreadyWorks
            ? _isCutOff ? result.Message!.Replace("Already works there", "Right format and size") : result.Message!
            : (Length is { } before ? $"{Sizes.Describe(before)} → " : "")
              + Sizes.Describe(result.OutputBytes)
              + (result.ReplacedOriginal ? ", replaced the original" : result.OutputPath is { } saved ? $", saved as {System.IO.Path.GetFileName(saved)}" : "")
              + (result.Message is null ? "" : $". {result.Message}");
        Set(FileState.Done, status, result.OutputPath);
        KeptOriginal = result.Outcome == Outcome.AlreadyWorks;
        if (result is { ReplacedOriginal: true, OutputPath: { } path })
            StartOver(path, result.OutputBytes);
    }

    /// <summary>The new file is all there is now. It was already cut, so doing that again would take off more.</summary>
    private void StartOver(string path, long length)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Length = length;
        NewName = null; // It has that name now.
        SaveFolder = null; // And it's in that folder.
        _isMade = true;
        _removesSound = false; // It's gone already.
        OnPropertyChanged(nameof(RemovesSound));
        Turn = Turn.None;
        TrimStart = TrimEnd = "";
        Crop = null;
        (_ownFix, _wantsShape) = (null, false);
        OnPropertyChanged(nameof(FixName));
        Sample = null;
        WasSampled = false;
    }

    /// <summary>Says which zip or PDF this finished file is in, or why there is none.</summary>
    public void PutIn(ConversionResult zip)
    {
        if (zip.OutputPath is { } path)
            Set(FileState.Done, Status, path);
        else
            Set(FileState.Failed, zip.Message!, null);
    }

    private void Set(FileState state, string status, string? output, string? details = null, string? link = null)
    {
        Link = link;
        KeptOriginal = _knownProblem = IsCopied = false;
        CopyText = "Copy Details";
        Details = details;
        State = state;
        Status = status;
        OutputPath = output;
    }
}
