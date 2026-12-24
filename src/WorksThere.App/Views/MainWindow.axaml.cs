using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WorksThere.App.ViewModels;
using WorksThere.Core;

namespace WorksThere.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDropping(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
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

    private MainViewModel? Model => DataContext as MainViewModel;

    // The panel scrolls when it's taller than the window, so every choice can be reached on a small screen.
    private void OnCardSettingsOpening(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: DestinationSettingsView panel })
            panel.MaxHeight = Math.Clamp(Bounds.Height - 120, 240, 560);
    }

    private void OnCardSettingsOpened(object? sender, EventArgs e) =>
        ((sender as Flyout)?.Target?.DataContext as DestinationCard)?.ShowSavedSize();

    // A press on the list of sites doesn't reach the card behind it.
    private void OnSiteListOpened(object? sender, EventArgs e)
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

    private async Task AddAsync(IEnumerable<IStorageItem> items)
    {
        if (Model is { } model)
            await model.AddPathsAsync(items.Select(i => i.TryGetLocalPath()).OfType<string>());
    }
}
