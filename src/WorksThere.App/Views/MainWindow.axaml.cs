using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorksThere.App.ViewModels;
using WorksThere.Core;

namespace WorksThere.App.Views;

public sealed partial class MainWindow : Window, IFeedbackWindow
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDropping(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        Activated += (_, _) => Model?.LookForApps();
        Closed += (_, _) => Model?.DeletePasted();
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
            FitIn(screen.WorkingArea.Size.ToSize(screen.Scaling));
    }

    /// <summary>
    /// Keeps the whole window on a small screen, or on one where Windows makes everything larger. Windows would
    /// put the title bar above the screen otherwise.
    /// </summary>
    /// <param name="room">The screen without the taskbar.</param>
    public void FitIn(Size room)
    {
        const double titleBar = 40; // With the edges, and a little to spare.
        (MinWidth, MinHeight) = (Math.Min(MinWidth, room.Width), Math.Min(MinHeight, room.Height - titleBar));
        (Width, Height) = (Math.Min(Width, room.Width), Math.Min(Height, room.Height - titleBar));
    }

    /// <summary>In a narrow window, the buttons next to a file take two lines, so its name still fits.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("narrow", e.NewSize.Width < 900);
    }

    /// <summary>Closing during a conversion cancels it cleanly first.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || Model is not { IsBusy: true } model)
            return;
        e.Cancel = true;
        Hide();
        await model.FinishAsync();
        Close();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is { } model)
            model.Feedback.Window = this;
    }

    /// <summary>The main screen only, drawn again as a picture. Settings, which cover it, aren't in it.</summary>
    public Bitmap? TakePicture()
    {
        var size = PixelSize.FromSize(MainScreen.Bounds.Size, RenderScaling);
        if (size.Width < 1 || size.Height < 1)
            return null;
        using var drawn = new RenderTargetBitmap(size, new Vector(96, 96) * RenderScaling);
        drawn.Render(MainScreen);
        // As a normal picture, because the window shows only a corner of a drawn one when Windows makes everything larger.
        using var file = new MemoryStream();
        drawn.Save(file, PngBitmapEncoderOptions.Default);
        file.Position = 0;
        return new Bitmap(file);
    }

    public async Task<Stream?> ChoosePictureAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a Picture",
            FileTypeFilter = [new("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }],
        });
        return files is [var file] ? await file.OpenReadAsync() : null;
    }

    public Task<bool> CopyAsync(Bitmap picture) => CopyAsync(clipboard => clipboard.SetBitmapAsync(picture));

    public Task<bool> CopyAsync(string text) => CopyAsync(clipboard => clipboard.SetTextAsync(text));

    private async Task<bool> CopyAsync(Func<IClipboard, Task> copy)
    {
        if (Clipboard is not { } clipboard)
            return false;
        try
        {
            await copy(clipboard);
            await clipboard.FlushAsync(); // It can still be pasted after the app has closed.
            return true;
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or TimeoutException)
        {
            return false; // Another program is using the clipboard.
        }
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    // The box can only take the keyboard once it's on screen.
    private void OnNameBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is TextBox { IsVisible: true } box)
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Input);
    }

    private void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || (sender as Control)?.DataContext is not FileItem file)
            return;
        e.Handled = true;
        if (e.Key == Key.Enter)
            file.FinishNaming();
        else
            file.CancelNaming();
        // Back to the name, so the keyboard doesn't lose its place in the list.
        var name = (sender as Control)?.GetVisualParent()?.GetVisualChildren().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("name"));
        Dispatcher.UIThread.Post(() => name?.Focus(), DispatcherPriority.Input);
    }

    private void OnNameLeft(object? sender, RoutedEventArgs e)
    {
        // A right-click menu, or another window, takes the keyboard only for a moment.
        if (sender is TextBox { DataContext: FileItem file, ContextFlyout: not { IsOpen: true } } && IsActive)
            file.FinishNaming();
    }

    // A press on an empty spot doesn't move the keyboard away from the box, but it does mean the name is finished.
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) is not { } box || !box.Classes.Contains("name"))
            Model?.FinishNaming();
    }

    // The panel scrolls when it's taller than the window, so every choice can be reached on a small screen.
    private void OnCardSettingsOpening(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: DestinationSettingsView panel })
            panel.MaxHeight = Math.Clamp(Bounds.Height - 120, 240, 560);
    }

    private void OnCardSettingsOpened(object? sender, EventArgs e) =>
        ((sender as Flyout)?.Target?.DataContext as DestinationCard)?.ShowSavedSize();

    // A press on a list doesn't reach the card behind it.
    private void OnCardListOpened(object? sender, EventArgs e)
    {
        if (Model is { } model && (sender as Control)?.DataContext is DestinationCard card)
            model.SelectedDestination = card;
    }

    private async void OnCopyDetails(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FileItem file || Clipboard is not { } clipboard
            || file.Report(Model?.Version ?? "") is not { } report)
            return;
        try
        {
            await clipboard.SetTextAsync(report);
            file.ShowCopied();
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or TimeoutException)
        {
            // Another program is using the clipboard. Pressing again works.
        }
    }

    private void ShowDropping(bool dropping) => DropArea.Classes.Set("dropping", dropping);

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var accepts = Model is { IsIdle: true } && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        ShowDropping(accepts);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        ShowDropping(false);
        await AddAsync(e.DataTransfer.TryGetFiles() ?? []);
    }

    private async void OnAddFiles(object? sender, RoutedEventArgs e) =>
        await AddAsync(await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose Files",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new("Files WorksThere Opens") { Patterns = FileKinds.Extensions.Select(x => "*" + x).ToList() },
                FilePickerFileTypes.All,
            ],
        }));

    private async void OnChooseFolder(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FileItem file || Model is not { } model)
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = $"Choose Where to Save {file.ShownName}",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(file.FolderText),
        });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
            model.ChooseFolder(file, path);
    }

    /// <summary>A text box that has the keyboard pastes text into itself first, so that never gets here.</summary>
    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Model is not { CanPaste: true } || Application.Current?.PlatformSettings?.HotkeyConfiguration.Paste.Any(g => g.Matches(e)) != true)
            return;
        e.Handled = true;
        await PasteAsync();
    }

    /// <summary>Adds the files on the clipboard, or else its picture, such as a screenshot.</summary>
    public async Task PasteAsync()
    {
        if (Model is not { } model || Clipboard is not { } clipboard)
            return;
        try
        {
            // Files go first, because some programs also copy a picture of what a file looks like.
            if (await clipboard.TryGetFilesAsync() is { Length: > 0 } files)
                await model.OpenPathsAsync([.. files.Select(f => f.TryGetLocalPath()).OfType<string>()]);
            else if (await clipboard.TryGetBitmapAsync() is { } picture)
            {
                using (picture)
                    await model.PasteAsync(path => picture.Save(path, PngBitmapEncoderOptions.Default));
            }
            else
                model.NothingToPaste();
        }
        catch (Exception problem) when (problem is System.Runtime.InteropServices.COMException or TimeoutException)
        {
            model.ClipboardIsBusy();
        }
    }

    private async void OnCopyFile(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is FileItem file)
            await CopyAsync(file);
    }

    /// <summary>Copies a finished file the way File Explorer does, so it can be pasted into a message or a folder.</summary>
    public async Task CopyAsync(FileItem file)
    {
        if (Model is not { } model || model.PathsToCopy(file) is not { Count: > 0 } paths)
            return;
        List<IStorageItem> items = [];
        foreach (var path in paths)
        {
            if (await (Directory.Exists(path) ? ToItem(StorageProvider.TryGetFolderFromPathAsync(path)) : ToItem(StorageProvider.TryGetFileFromPathAsync(path))) is { } item)
                items.Add(item);
        }
        if (await CopyAsync(clipboard => clipboard.SetFilesAsync(items)))
            model.ShowCopied(file);
        else
            model.ClipboardIsBusy();

        static async Task<IStorageItem?> ToItem<T>(Task<T?> found) where T : class, IStorageItem => await found;
    }

    private async Task AddAsync(IEnumerable<IStorageItem> items)
    {
        if (Model is { } model)
            await model.AddPathsAsync(items.Select(i => i.TryGetLocalPath()).OfType<string>());
    }
}
