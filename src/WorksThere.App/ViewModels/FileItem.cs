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
public sealed partial class FileItem(string path) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed), nameof(CanShow))]
    public partial FileState State { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Ready";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow))]
    public partial string? OutputPath { get; private set; }

    public bool IsFailed => State == FileState.Failed;
    public bool CanShow => State == FileState.Done && OutputPath is not null;

    public void Reset() => Set(FileState.Waiting, "Ready", null);

    public void Start() => Set(FileState.Working, "Converting…", null);

    public void Finish(ConversionResult result)
    {
        if (result.Outcome == Outcome.Failed)
        {
            Set(FileState.Failed, result.Message ?? "Something went wrong.", null);
            return;
        }

        var status = result.Outcome == Outcome.AlreadyWorks
            ? result.Message!
            : $"Saved as {System.IO.Path.GetFileName(result.OutputPath)}, {Sizes.Describe(result.OutputBytes)}"
              + (result.Message is null ? "" : $". {result.Message}");
        Set(FileState.Done, status, result.OutputPath);
    }

    private void Set(FileState state, string status, string? output)
    {
        State = state;
        Status = status;
        OutputPath = output;
    }
}
