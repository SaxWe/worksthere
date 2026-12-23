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
    public bool IsVideo { get; } = VideoFormats.HasVideoExtension(path);
    public string Name { get; } = System.IO.Path.GetFileName(path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed), nameof(CanShow))]
    public partial FileState State { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = Describe(LengthOf(path), null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow))]
    public partial string? OutputPath { get; private set; }

    public bool IsFailed => State == FileState.Failed;
    public bool CanShow => State == FileState.Done && OutputPath is not null;

    /// <summary>What a small part of the file says about its size after converting. Null until it's known.</summary>
    public FileSample? Sample { get; set; }
    public bool WasSampled { get; set; }

    private long? Length { get; } = LengthOf(path);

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
    public void Expect(Estimate? estimate)
    {
        if (State == FileState.Waiting)
            Status = Describe(Length, estimate);
    }

    private static string Describe(long? length, Estimate? estimate) => (length, estimate) switch
    {
        (null, _) => "Ready",
        ({ } now, null) => Sizes.Describe(now),
        ({ } now, { Unchanged: true }) => Sizes.Describe(now) + ", already works there",
        ({ } now, { } then) => $"{Sizes.Describe(now)} → about {Sizes.Describe(then.Bytes)}",
    };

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
            : (Length is { } before ? $"{Sizes.Describe(before)} → " : "")
              + $"{Sizes.Describe(result.OutputBytes)}, saved as {System.IO.Path.GetFileName(result.OutputPath)}"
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
