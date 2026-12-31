using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>The panel that shows a file before and after converting, without saving anything.</summary>
public sealed partial class PreviewViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _closed = new();

    public PreviewViewModel(FileItem file, BatchOptions options, int files, string place)
    {
        File = file;
        Place = place;
        Loading = LoadAsync(options, files);
    }

    public FileItem File { get; }
    public string Place { get; }
    public string BeforeText => "Before, " + Sizes.Describe(File.Length ?? 0);

    /// <summary>Finishes when the pictures are shown.</summary>
    public Task Loading { get; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial Bitmap? Before { get; private set; }

    [ObservableProperty]
    public partial Bitmap? After { get; private set; }

    [ObservableProperty]
    public partial string AfterText { get; private set; } = "After";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Zoom))]
    public partial bool IsCloseUp { get; set; }

    public double Zoom => IsCloseUp ? 5 : 1;

    [ObservableProperty]
    public partial Point Center { get; set; } = new(0.5, 0.5);

    private async Task LoadAsync(BatchOptions options, int files)
    {
        try
        {
            var (fix, trim, crop, turn) = (File.Fix, File.Trim, File.Crop, File.Turn);
            var (result, problem) = await Task.Run(() => PreviewMaker.Make(File.Path, options, files, fix, trim, crop, turn, _closed.Token));
            if (_closed.IsCancellationRequested)
                return;
            Problem = problem;
            if (result is null)
                return;
            Before = new(new MemoryStream(result.Before));
            After = new(new MemoryStream(result.After));
            if (result.Bytes is { } bytes)
                AfterText = $"After, {(File.IsVideo ? "about " : "")}{Sizes.Describe(bytes)}";
        }
        catch (OperationCanceledException)
        {
            // The panel was closed.
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void Dispose() => _closed.Cancel();
}
