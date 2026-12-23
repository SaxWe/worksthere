using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ImageMagick;
using WorksThere.Core;

namespace PhotoViewer;

/// <summary>Lists the photos in a folder, shows the chosen one and says what metadata it holds.</summary>
public sealed class ViewerWindow : Window
{
    private readonly string _folder;
    private readonly ListBox _list = new() { Width = 230 };
    private readonly Image _picture = new() { Margin = new Thickness(12) };
    private readonly TextBlock _details = new() { Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? _shown;

    /// <param name="path">A folder, or a photo to show first.</param>
    public ViewerWindow(string path)
    {
        path = Path.GetFullPath(path);
        var isFolder = Directory.Exists(path);
        _folder = isFolder ? path : Path.GetDirectoryName(path)!;

        Title = "Photo Viewer";
        Width = 860;
        Height = 600;

        var right = new DockPanel();
        DockPanel.SetDock(_details, Dock.Bottom);
        right.Children.Add(_details);
        right.Children.Add(_picture);
        var all = new DockPanel();
        DockPanel.SetDock(_list, Dock.Left);
        all.Children.Add(_list);
        all.Children.Add(right);
        Content = all;

        _list.SelectionChanged += (_, _) => ShowSelected();
        RefreshList();
        _list.SelectedItem = isFolder ? _list.Items.FirstOrDefault() : Path.GetFileName(path);

        // New photos appear by themselves while WorksThere converts.
        _refresh.Tick += (_, _) => RefreshList();
        _refresh.Start();
        Closed += (_, _) => _refresh.Stop();
    }

    public string Details => _details.Text ?? "";

    public void RefreshList()
    {
        string[] names;
        try
        {
            names = [.. Directory.EnumerateFiles(_folder).Where(PhotoFormats.HasPhotoExtension)
                .Select(f => Path.GetFileName(f)).Order(StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (names.SequenceEqual(_list.Items.Cast<string>()))
            return;
        var selected = _list.SelectedItem;
        _list.ItemsSource = names;
        _list.SelectedItem = names.Contains(selected) ? selected : names.FirstOrDefault();
    }

    private async void ShowSelected()
    {
        if (_list.SelectedItem is not string name || name == _shown)
            return;
        _shown = name;
        Title = name + " - Photo Viewer";
        _details.Text = "Opening…";
        try
        {
            var path = Path.Combine(_folder, name);
            var (picture, details) = await Task.Run(() => Load(path));
            if (_shown != name)
                return;
            _picture.Source = picture;
            _details.Text = details;
        }
        catch (Exception e) when (e is MagickException or IOException or UnauthorizedAccessException)
        {
            if (_shown != name)
                return;
            _picture.Source = null;
            _details.Text = "This photo couldn't be opened.";
        }
    }

    private static (Bitmap Picture, string Details) Load(string path)
    {
        var data = File.ReadAllBytes(path);
        using var image = new MagickImage(data);
        var kinds = Metadata.Find(image);
        image.AutoOrient();
        var details = $"{image.Width} × {image.Height}, {Math.Max(1, data.Length / 1000):N0} KB. Metadata: "
            + (kinds == MetadataKinds.None ? "none found." : Describe(kinds) + ".");

        if (image.GetColorProfile() is not null)
            image.TransformColorSpace(ColorProfiles.SRGB);
        image.Resize(new MagickGeometry(1600, 1600) { Greater = true });
        using var stream = new MemoryStream(image.ToByteArray(MagickFormat.Bmp));
        return (new Bitmap(stream), details);
    }

    private static string Describe(MetadataKinds kinds)
    {
        var parts = new List<string>();
        if (kinds.HasFlag(MetadataKinds.Location))
            parts.Add("location");
        if (kinds.HasFlag(MetadataKinds.DateTaken))
            parts.Add("date taken");
        if (kinds.HasFlag(MetadataKinds.Camera))
            parts.Add("camera details");
        if (kinds.HasFlag(MetadataKinds.NamesAndNotes))
            parts.Add("names, notes or editing data");
        return string.Join(", ", parts);
    }
}
