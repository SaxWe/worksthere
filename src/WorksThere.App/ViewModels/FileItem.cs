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
public sealed partial class FileItem(string path, Action? choiceChanged = null, Action<FileItem>? cropChosen = null) : ObservableObject
{
    private static readonly (ShapeFix Fix, string Name)[] Fixes =
        [(ShapeFix.LeaveAsIs, "Leave As Is"), (ShapeFix.Crop, "Crop"), (ShapeFix.AddBorders, "Add Borders")];

    public string Path { get; } = path;
    public bool IsVideo { get; } = VideoFormats.HasVideoExtension(path);
    public string Name { get; } = System.IO.Path.GetFileName(path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed), nameof(IsWorking), nameof(CanShow), nameof(CanTrim))]
    public partial FileState State { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = Describe(LengthOf(path), null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow), nameof(CanTrim))]
    public partial string? OutputPath { get; private set; }

    /// <summary>From 0 to 100. Photos are too quick to have steps, so theirs just shows activity.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    /// <summary>True when this file has another shape than the picked one.</summary>
    [ObservableProperty]
    public partial bool NeedsFix { get; private set; }

    [ObservableProperty]
    public partial string FixNote { get; private set; } = "";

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
    public ShapeFix Fix => NeedsFix ? _ownFix ?? _usualFix : ShapeFix.LeaveAsIs;

    public void AskForFix(bool isNeeded, ShapeFix usual, string note)
    {
        (NeedsFix, FixNote) = (isNeeded, note);
        if (usual != _usualFix)
        {
            _usualFix = usual;
            OnPropertyChanged(nameof(FixName));
        }
        OnPropertyChanged(nameof(CanPlaceCrop));
    }

    /// <summary>Finished videos show their folder button in the same place.</summary>
    public bool CanTrim => IsVideo && !CanShow && Sample?.Duration is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimProblem))]
    public partial string TrimStart { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimProblem))]
    public partial string TrimEnd { get; set; } = "";

    public bool IsTrimmed => IsVideo && !(string.IsNullOrWhiteSpace(TrimStart) && string.IsNullOrWhiteSpace(TrimEnd));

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
    public bool CanShow => State == FileState.Done && OutputPath is not null;

    /// <summary>What a small part of the file says about its size after converting. Null until it's known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LengthText), nameof(CanTrim))]
    public partial FileSample? Sample { get; set; }

    public bool WasSampled { get; set; }

    /// <summary>The kinds of video already measured, so one that can't be isn't tried again.</summary>
    public HashSet<VideoFormat> Measured { get; } = [];

    public long? Length { get; } = LengthOf(path);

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

    /// <summary>Shows the size now and the size to expect.</summary>
    public void Expect(Estimate? estimate, bool isComing)
    {
        if (State == FileState.Waiting)
            Status = Describe(Length, estimate) + (estimate is null && isComing ? " → calculating…" : "");
    }

    private static string Describe(long? length, Estimate? estimate) => (length, estimate) switch
    {
        (null, _) => "Ready",
        ({ } now, null) => Sizes.Describe(now),
        ({ } now, { Unchanged: true }) => Sizes.Describe(now) + ", already works there",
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
            Set(FileState.Failed, result.Message ?? "Something went wrong.", null);
            return;
        }

        var status = result.Outcome == Outcome.AlreadyWorks
            ? result.Message!
            : (Length is { } before ? $"{Sizes.Describe(before)} → " : "")
              + Sizes.Describe(result.OutputBytes)
              + (result.OutputPath is { } saved ? $", saved as {System.IO.Path.GetFileName(saved)}" : "")
              + (result.Message is null ? "" : $". {result.Message}");
        Set(FileState.Done, status, result.OutputPath);
    }

    /// <summary>Says which zip this finished file is in, or why there is none.</summary>
    public void PutIn(ConversionResult zip)
    {
        if (zip.OutputPath is { } path)
            Set(FileState.Done, Status, path);
        else
            Set(FileState.Failed, zip.Message!, null);
    }

    private void Set(FileState state, string status, string? output)
    {
        State = state;
        Status = status;
        OutputPath = output;
    }
}
