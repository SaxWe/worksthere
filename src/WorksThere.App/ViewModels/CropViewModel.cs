using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>The panel for choosing which part of a photo or video a crop keeps.</summary>
public sealed partial class CropViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _closed = new();

    public CropViewModel(FileItem file, PictureShape shape)
    {
        File = file;
        Shape = shape;
        Loading = LoadAsync();
    }

    public FileItem File { get; }
    public PictureShape Shape { get; }

    /// <summary>Finishes when the picture is shown.</summary>
    public Task Loading { get; }

    [ObservableProperty]
    public partial Bitmap? Picture { get; private set; }

    [ObservableProperty]
    public partial bool Failed { get; private set; }

    public CropPlace Place
    {
        get => (File.Crop ?? new()).For(Shape);
        set
        {
            if (value is null || value == Place)
                return;
            File.Crop = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Percent));
        }
    }

    /// <summary>A free frame has a width and a height, so one slider can't set it.</summary>
    public bool HasOneSize => !Shape.IsFree;

    /// <summary>The frame's size, for the slider.</summary>
    public double Percent
    {
        get => HasOneSize ? Math.Round(Place.Scale * 100) : 100;
        set
        {
            if (HasOneSize && value != Percent)
                Place = Place with { Scale = value / 100 };
        }
    }

    public string Hint => (Shape.IsFree
            ? "Drag an edge or a corner to make the frame any shape, or drag inside it to move it."
            : "Drag the frame to move it, or a corner to resize it.")
        + (File.IsVideo ? " All of the video is cropped the same way." : "");

    [RelayCommand]
    private void Reset() => Place = new();

    private async Task LoadAsync()
    {
        try
        {
            var picture = await Task.Run(() => PreviewMaker.ToCrop(File.Path, File.Trim, 1600, File.Turn, _closed.Token));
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
