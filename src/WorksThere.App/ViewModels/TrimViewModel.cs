using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using WorksThere.Core;

namespace WorksThere.App.ViewModels;

/// <summary>The panel for choosing which part of a video to keep. Dragging and typing change the same times.</summary>
public sealed partial class TrimViewModel : ObservableObject, IDisposable
{
    private const int StripPictures = 10;
    private readonly CancellationTokenSource _closed = new();
    private double? _wanted;
    private readonly Task _loadingStrip;
    private Task _loadingFrame = Task.CompletedTask;

    public TrimViewModel(FileItem file)
    {
        File = file;
        Maximum = file.Sample!.Duration!.Value.TotalSeconds;
        File.PropertyChanged += OnFileChanged;
        Show(Start);
        _loadingStrip = LoadStripAsync();
    }

    public FileItem File { get; }
    public double Maximum { get; }
    public ObservableCollection<Bitmap> Strip { get; } = [];

    /// <summary>Finishes when no pictures are being loaded.</summary>
    public Task Loading => Task.WhenAll(_loadingStrip, _loadingFrame);

    [ObservableProperty]
    public partial Bitmap? Frame { get; private set; }

    public double Start
    {
        get => File.Trim?.Start is { } time ? Math.Min(time.TotalSeconds, Maximum) : 0;
        set
        {
            if (Math.Abs(value - Start) < 0.001)
                return;
            File.TrimStart = value <= 0 ? "" : Sizes.DescribeTime(TimeSpan.FromSeconds(value), tenths: true);
        }
    }

    public double End
    {
        get => File.Trim?.End is { } time ? Math.Min(time.TotalSeconds, Maximum) : Maximum;
        set
        {
            if (Math.Abs(value - End) < 0.001)
                return;
            File.TrimEnd = value >= Maximum ? "" : Sizes.DescribeTime(TimeSpan.FromSeconds(value), tenths: true);
        }
    }

    public string Selected => File.TrimProblem
        ? ""
        : $"Keeps {Sizes.DescribeTime(TimeSpan.FromSeconds(Math.Max(0, End - Start)), tenths: true)} of {Sizes.DescribeTime(TimeSpan.FromSeconds(Maximum), tenths: true)}";

    private void OnFileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(FileItem.TrimStart) or nameof(FileItem.TrimEnd)))
            return;
        OnPropertyChanged(nameof(Start));
        OnPropertyChanged(nameof(End));
        OnPropertyChanged(nameof(Selected));
        if (!File.TrimProblem)
            Show(e.PropertyName == nameof(FileItem.TrimStart) ? Start : End);
    }

    /// <summary>Shows the picture at a time. While one loads, only the latest request is kept.</summary>
    private void Show(double seconds)
    {
        // There is no picture exactly at the end.
        _wanted = Math.Clamp(seconds, 0, Math.Max(0, Maximum - 0.1));
        if (_loadingFrame.IsCompleted)
            _loadingFrame = LoadFramesAsync();
    }

    private async Task LoadFramesAsync()
    {
        while (_wanted is { } time && !_closed.IsCancellationRequested)
        {
            _wanted = null;
            // Sound has one picture, of all of it.
            if (File.IsSound && Frame is not null)
                continue;
            if (await (File.IsSound ? LoadLoudnessAsync(0, Maximum, 1200, 400) : LoadAsync(time, 960, quick: false)) is { } picture)
            {
                var old = Frame;
                Frame = picture;
                old?.Dispose();
            }
        }
    }

    private async Task LoadStripAsync()
    {
        for (var i = 0; i < StripPictures && !_closed.IsCancellationRequested; i++)
        {
            var part = Maximum / StripPictures;
            if (await (File.IsSound ? LoadLoudnessAsync(part * i, part, 160, 58) : LoadAsync(part * (i + 0.5), 160, quick: true)) is { } picture)
                Strip.Add(picture);
        }
    }

    private Task<Bitmap?> LoadAsync(double seconds, uint width, bool quick) =>
        LoadAsync(cancel => FrameReader.Read(File.Path, TimeSpan.FromSeconds(seconds), width, quick, turn: File.Turn, cancel: cancel));

    private Task<Bitmap?> LoadLoudnessAsync(double start, double length, uint width, uint height) =>
        LoadAsync(cancel => FrameReader.ReadLoudness(File.Path, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(length), width, height, cancel));

    private async Task<Bitmap?> LoadAsync(Func<CancellationToken, byte[]?> read)
    {
        try
        {
            var picture = await Task.Run(() => read(_closed.Token));
            return picture is null || _closed.IsCancellationRequested ? null : new Bitmap(new MemoryStream(picture));
        }
        catch (Exception e) when (e is OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _closed.Cancel();
        File.PropertyChanged -= OnFileChanged;
    }
}
