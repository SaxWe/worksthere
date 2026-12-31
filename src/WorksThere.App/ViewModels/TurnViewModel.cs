using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>The panel for turning a photo or video that is on its side.</summary>
public sealed partial class TurnViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _closed = new();

    public TurnViewModel(FileItem file)
    {
        File = file;
        Loading = LoadAsync();
    }

    public FileItem File { get; }

    /// <summary>Finishes when the picture is shown.</summary>
    public Task Loading { get; }

    /// <summary>The picture before turning. The view turns it, which is quicker than loading it again.</summary>
    [ObservableProperty]
    public partial Bitmap? Picture { get; private set; }

    [ObservableProperty]
    public partial bool Failed { get; private set; }

    public string Hint => File.IsVideo ? "All of the video is rotated the same way." : "The new photo is saved the way you see it here.";

    [RelayCommand]
    private void Right() => File.TurnRight();

    [RelayCommand]
    private void Left() => File.TurnLeft();

    [RelayCommand]
    private void Reset() => File.TurnTo(Turn.None);

    private async Task LoadAsync()
    {
        try
        {
            var picture = await Task.Run(() => PreviewMaker.ToCrop(File.Path, File.Trim, 1600, cancel: _closed.Token));
            if (_closed.IsCancellationRequested)
                return;
            Failed = picture is null;
            if (picture is not null)
                Picture = new(new MemoryStream(picture));
        }
        catch (OperationCanceledException)
        {
            // The panel was closed.
        }
    }

    public void Dispose() => _closed.Cancel();
}
