using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorksThere.App.Tests;
using WorksThere.App.ViewModels;
using WorksThere.App.Views;
using WorksThere.Core;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace WorksThere.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class MainWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-app-test-").FullName;

    static MainWindowTests()
    {
        // The app only uses the FFmpeg it comes with. Tests get theirs from the PC.
        VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";
        UseOwnBin();
    }

    /// <summary>Only Windows has a Recycle Bin, and tests shouldn't fill it.</summary>
    internal static void UseOwnBin() => RecycleBin.Send = path =>
    {
        File.Delete(path);
        return RecycleResult.Moved;
    };

    public void Dispose()
    {
        // The window can still be looking at a file to estimate its size.
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
                return;
            }
            catch (IOException) when (i < 50)
            {
                Thread.Sleep(100);
            }
        }
    }

    private string Sample(string name)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", "sideways.heic"), path);
        return path;
    }

    private static (MainWindow Window, MainViewModel Model) Open(AppSettings? settings = null)
    {
        var model = new MainViewModel(settings ?? new AppSettings(), _ => true);
        var window = new MainWindow { DataContext = model };
        window.Show();
        return (window, model);
    }

    /// <summary>Set WORKSTHERE_SCREENSHOTS to a folder to keep pictures of the window.</summary>
    private static void Capture(Window window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("WORKSTHERE_SCREENSHOTS") is { Length: > 0 } folder)
            frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static DestinationKind[] Kinds => Enum.GetValues<DestinationKind>();
    private static DestinationCard Get(MainViewModel model, DestinationKind kind) => model.Destinations.Single(d => d.Kind == kind);

    [AvaloniaFact]
    public async Task Photos_convert_from_the_window()
    {
        var (window, model) = Open();
        Capture(window, "1-empty");
        Assert.False(model.ConvertCommand.CanExecute(null));

        var broken = Path.Combine(_folder, "Broken.heic");
        File.WriteAllText(broken, "not a photo");
        await model.AddPathsAsync([Sample("IMG_4021.HEIC"), Sample("IMG_4022.HEIC"), broken]);
        Assert.Equal("Convert 3 Files", model.ConvertLabel);
        Capture(window, "2-ready");

        await model.ConvertCommand.ExecuteAsync(null);

        Assert.True(File.Exists(Path.Combine(_folder, "IMG_4021.jpg")));
        Assert.Equal([FileState.Done, FileState.Done, FileState.Failed], model.Files.Select(f => f.State));
        Assert.Equal("2 files converted. 1 couldn't be converted.", model.Notice);
        Assert.True(model.IsIdle);
        Assert.Equal("Convert 1 File", model.ConvertLabel); // Only the failed one is left to try.
        Capture(window, "3-done");
    }

    [AvaloniaFact]
    public async Task Copied_files_and_screenshots_can_be_pasted_and_finished_files_copied()
    {
        var pictures = Path.Combine(_folder, "Pictures", "WorksThere");
        var model = new MainViewModel(new AppSettings(), picturesFolder: pictures);
        var window = new MainWindow { DataContext = model };
        window.Show();
        void Paste()
        {
            window.KeyPress(Avalonia.Input.Key.V, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.V, "v");
            Dispatcher.UIThread.RunJobs();
        }
        async Task Until(Func<bool> isDone)
        {
            for (var i = 0; i < 400 && !isDone(); i++)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.True(isDone());
        }

        await window.Clipboard!.SetTextAsync("only text");
        Paste();
        await Until(() => model.Notice is not null);
        Assert.Equal("There are no files or pictures to paste.", model.Notice);

        var photo = Sample("IMG_4021.HEIC");
        await window.Clipboard!.SetFileAsync((await window.StorageProvider.TryGetFileFromPathAsync(photo))!);
        Paste();
        await Until(() => model.Files.Count == 1);
        Assert.Equal(photo, model.Files[0].Path);
        Assert.Equal((null, "Convert 1 File"), (model.Notice, model.ConvertLabel));

        // A text box keeps what is pasted for itself.
        model.RenameCommand.Execute(model.Files[0]);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        await window.Clipboard!.SetTextAsync("Beach");
        Paste();
        await Until(() => model.Files[0].TypedName == "Beach");
        model.Files[0].CancelNaming();

        // A screenshot has no file yet, so its new file goes to Pictures, also when it already works.
        model.OpenSettingsCommand.Execute(null);
        await window.Clipboard!.SetBitmapAsync(new RenderTargetBitmap(new(320, 200)));
        Paste();
        Assert.Single(model.Files); // Settings cover the list.
        model.CloseSettingsCommand.Execute(null);
        Paste();
        await Until(() => model.Files.Count == 2 && model.Files.All(f => f.WasSampled && f.Sample is not null));
        var pasted = model.Files[1];
        Assert.Matches(@"^Pasted \d{4}-\d\d-\d\d \d\d-\d\d-\d\d\.png$", pasted.Name);
        Assert.Contains("Pasted pictures are saved in Pictures", model.SaveNote);
        Capture(window, "6-pasted");
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal([_folder, pictures], model.Files.Select(f => Path.GetDirectoryName(f.OutputPath)));
        Assert.Equal((320u, 200u), (FileFacts.Read(pasted.OutputPath!).Width, FileFacts.Read(pasted.OutputPath!).Height));

        // Only what was copied last says so.
        await window.CopyAsync(model.Files[0]);
        await window.CopyAsync(pasted);
        Assert.Equal(["Copy", "Copied"], model.Files.Select(f => f.CopyFileText));
        Assert.Equal(pasted.OutputPath, (await window.Clipboard!.TryGetFileAsync())!.TryGetLocalPath());
        Capture(window, "6-copied");
        File.Delete(pasted.OutputPath!);
        await window.CopyAsync(pasted);
        Assert.Equal("That file has been moved or deleted.", model.Notice);

        // With Replace the Original, the pasted picture becomes a normal file in Pictures.
        model.ReplaceOriginals = true;
        model.RemoveCommand.Execute(model.Files[0]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal((FileState.Done, pictures, pasted.OutputPath), (pasted.State, Path.GetDirectoryName(pasted.Path), pasted.Path));

        // Nothing stays in the temporary folder.
        await window.Clipboard!.SetBitmapAsync(new RenderTargetBitmap(new(32, 20)));
        Paste();
        await Until(() => model.Files.Count == 2 && model.Files.All(f => f.WasSampled));
        var temporary = Path.GetDirectoryName(model.Files[1].Path)!;
        Assert.True(Directory.Exists(temporary));
        await model.FinishAsync();
        window.Close();
        Assert.False(Directory.Exists(temporary));
    }

    [AvaloniaFact]
    public async Task Photos_can_be_rotated_and_videos_can_lose_their_sound()
    {
        var clip = Path.Combine(_folder, "clip.mp4");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=320x240:d=2", "-f", "lavfi", "-i", "sine=d=2", "-pix_fmt", "yuv420p", clip],
            TestContext.Current.CancellationToken);
        var (window, model) = Open();
        var photo = Sample("a.heic");
        await model.AddPathsAsync([photo]);
        await model.AddPathsAsync([clip]);
        async Task Known()
        {
            for (var i = 0; i < 400 && model.Files.Any(f => f.Sample is null || f.Status.Contains("calculating")); i++)
                await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        await Known();
        Assert.All(model.Files, f => Assert.True(f.CanTurn));
        Assert.EndsWith("already works there", model.Files[1].Status);

        model.OpenTurnCommand.Execute(model.Files[1]);
        var panel = model.TurnPanel!;
        await panel.Loading;
        panel.LeftCommand.Execute(null);
        Capture(window, "4-rotate");
        Assert.Equal((Turn.Left, "Rotated left"), (model.Files[1].Turn, model.Files[1].TurnText));
        panel.RightCommand.Execute(null);
        Assert.False(model.Files[1].IsTurned);
        panel.RightCommand.Execute(null);
        model.ClosePanelCommand.Execute(null);
        Assert.Null(model.TurnPanel);
        await Known();
        Assert.Contains("→ about", model.Files[1].Status);

        Assert.Equal([false, true], model.Files.Select(f => f.CanRemoveSound)); // Only on a video that has sound.
        model.Files[1].RemovesSound = true;
        model.Files[0].TurnRight();
        await Known();
        Capture(window, "4-rotated");
        (window.Width, window.Height) = (760, 600);
        model.SelectedDestination = Get(model, DestinationKind.Social);
        Get(model, DestinationKind.Social).Site = "Instagram";
        await Known();
        Capture(window, "4-rotated-narrow");
        model.SelectedDestination = Get(model, DestinationKind.Everywhere);
        var before = FileFacts.Read(photo);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal(["a_rotated.jpg", "clip_rotated_nosound.mp4"], model.Files.Select(f => Path.GetFileName(f.OutputPath)));
        var made = FileFacts.Read(model.Files[1].OutputPath!);
        Assert.Equal((240u, 320u, null), (made.Width, made.Height, made.AudioCodec));
        Capture(window, "4-rotated-done");

        // Changing it only needs that video again.
        model.Files[1].RemovesSound = false;
        Assert.Equal([FileState.Done, FileState.Waiting], model.Files.Select(f => f.State));
        model.Files[1].RemovesSound = true;

        // Sound-only choices keep the sound.
        var format = Get(model, DestinationKind.FormatResize);
        model.SelectedDestination = format;
        format.VideoKind = "MP3 Sound Only";
        Assert.False(model.Files[1].CanRemoveSound);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal("clip_converted.mp3", Path.GetFileName(model.Files[1].OutputPath));

        // Once replaced, the sound is gone, so there is nothing left to offer.
        format.VideoKind = "MP4 Video";
        model.ReplaceOriginals = true;
        await model.ConvertCommand.ExecuteAsync(null);
        await Known();
        Assert.Equal((false, false, FileState.Done), (model.Files[1].CanRemoveSound, model.Files[1].RemovesSound, model.Files[1].State));
        Assert.Null(FileFacts.Read(model.Files[1].Path).AudioCodec);
        model.ReplaceOriginals = false;

        // A crop keeps its place in the picture.
        var file = model.Files[0];
        file.TurnTo(Turn.None);
        file.Crop = new(0.2, 0.3, 0.4, 0.5);
        file.TurnRight();
        Assert.Equal(new CropPlace(0.7, 0.2, 0.5, 0.4), file.Crop);
        file.TurnLeft();
        Assert.Equal((0.2, 0.4, 0.5), (Math.Round(file.Crop!.CenterX, 3), file.Crop.Scale, file.Crop.FreeHeight));
        await model.FinishAsync();
    }

    [AvaloniaFact]
    public async Task A_name_in_the_list_can_be_clicked_and_changed()
    {
        var (window, model) = Open();
        await model.AddPathsAsync([Sample("IMG_4021.HEIC"), Sample("IMG_4022.HEIC")]);
        model.SelectedDestination = Get(model, DestinationKind.Social);
        var file = model.Files[0];

        T Part<T>(FileItem of) where T : Control
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return window.GetVisualDescendants().OfType<T>().Single(c => c.Classes.Contains("name") && c.DataContext == of);
        }
        void Press(Control control, Point? at = null)
        {
            var point = control.TranslatePoint(at ?? new Point(8, 8), window)!.Value;
            window.MouseDown(point, Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        void Key(Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical)
        {
            window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, physical, null);
            Dispatcher.UIThread.RunJobs();
        }

        // Clicking selects the whole name, so typing replaces it.
        Press(Part<Button>(file));
        Assert.True(file.IsNaming);
        Assert.Equal("IMG_4021", file.TypedName);
        Assert.True(Part<TextBox>(file).IsFocused);
        window.KeyTextInput("Beach: day 1");
        Assert.True(file.NameProblem);
        Capture(window, "5-name-typing");
        Key(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
        Assert.Equal((false, "Beach day 1"), (file.IsNaming, file.ShownName));
        Assert.True(Part<Button>(file).IsFocused);

        // Escape keeps the name there was.
        Press(Part<Button>(file));
        window.KeyTextInput("Oops");
        Key(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
        Assert.Equal((false, "Beach day 1"), (file.IsNaming, file.ShownName));

        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal(["Beach day 1.jpg", "IMG_4022_discord.jpg"], model.Files.Select(f => Path.GetFileName(f.OutputPath)));
        Assert.True(File.Exists(Path.Combine(_folder, "IMG_4021.HEIC")));
        Capture(window, "5-name-changed");

        // A new name only needs that file again. Pressing an empty spot finishes it, also when Convert is off.
        Press(Part<Button>(model.Files[1]));
        window.KeyTextInput("Sunset.jpg");
        Press(window.FindControl<Border>("DropArea")!, new Point(200, 400));
        Assert.Equal("Sunset", model.Files[1].NewName);
        Assert.Equal([FileState.Done, FileState.Waiting], model.Files.Select(f => f.State));

        // Pressing Convert keeps what is in the box, and an empty box brings back the usual name.
        model.RenameCommand.Execute(file);
        file.TypedName = " ";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.False(file.IsRenamed);
        Assert.Equal(["IMG_4021_discord.jpg", "Sunset.jpg"], model.Files.Select(f => Path.GetFileName(f.OutputPath)));
        await model.FinishAsync();
    }

    [AvaloniaFact]
    public async Task One_file_can_get_its_own_folder()
    {
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        await model.AddPathsAsync([Sample("IMG_4021.HEIC"), Sample("IMG_4022.HEIC")]);
        var other = Directory.CreateDirectory(Path.Combine(_folder, "Beach Trip")).FullName;
        List<Button> Shown()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return [.. window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("folder") && b.IsEffectivelyVisible)];
        }

        // Off by default, and then nothing about folders is in the list.
        Assert.False(model.ChoosesFolders);
        Assert.Empty(Shown());
        model.ChooseFolder(model.Files[0], other);
        Assert.False(model.Files[0].HasOwnFolder);

        model.ChoosesFolders = true;
        Assert.True(AppSettings.Load(path).FolderPerFile);
        Assert.Equal(2, Shown().Count);
        Assert.Equal([_folder, _folder], model.Files.Select(f => f.FolderText));

        model.ChooseFolder(model.Files[0], other);
        Assert.Equal([other, _folder], model.Files.Select(f => f.FolderText));
        Assert.Equal(3, Shown().Count); // With the one that goes back.
        Assert.Contains("own folder", model.SaveNote);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal([Path.Combine(other, "IMG_4021.jpg"), Path.Combine(_folder, "IMG_4022.jpg")], model.Files.Select(f => f.OutputPath));
        Capture(window, "5-own-folder");

        // Going back only needs that file again.
        model.UseUsualFolderCommand.Execute(model.Files[0]);
        Assert.Equal([FileState.Waiting, FileState.Done], model.Files.Select(f => f.State));
        Assert.Equal(_folder, model.Files[0].FolderText);

        // A zip goes where its first file says, so only that one shows a folder.
        model.SelectedDestination = Get(model, DestinationKind.Email);
        Get(model, DestinationKind.Email).Zip = true;
        Assert.Equal([true, false], model.Files.Select(f => f.ShowsFolder));

        // A file that already works isn't saved again, so it doesn't claim to go to Pictures.
        Get(model, DestinationKind.Email).Zip = false;
        model.SelectedDestination = Get(model, DestinationKind.Everywhere);
        model.SavesToPictures = true;
        await model.AddPathsAsync([Path.Combine(_folder, "IMG_4022.jpg")]);
        for (var i = 0; i < 400 && !model.Files[2].Status.Contains("already"); i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal([model.PicturesFolder, model.PicturesFolder, _folder], model.Files.Select(f => f.FolderText));

        // Turning it off forgets the folder, because nobody could see it anymore.
        model.ChooseFolder(model.Files[0], other);
        model.ChoosesFolders = false;
        Assert.False(model.Files[0].HasOwnFolder);
        Assert.Empty(Shown());
        Assert.DoesNotContain("own folder", model.SaveNote);
        await model.FinishAsync();
    }

    [AvaloniaFact]
    public async Task Folders_are_searched_and_other_files_are_mentioned()
    {
        var (_, model) = Open();
        Sample("trip/a.heic");
        Sample("trip/day two/b.HEIC");
        File.WriteAllText(Path.Combine(_folder, "trip", "clip.mov"), "");
        File.WriteAllText(Path.Combine(_folder, "trip", "notes.ini"), "");

        await model.AddPathsAsync([Path.Combine(_folder, "trip")]);
        await model.AddPathsAsync([Path.Combine(_folder, "trip", "a.heic")]); // Already in the list.

        Assert.Equal(["a.heic", "b.HEIC", "clip.mov"], model.Files.Select(f => f.Name).Order());
        Assert.Null(model.Notice);
    }

    [AvaloniaFact]
    public async Task Format_and_resize_limits_are_optional_and_bad_ones_are_ignored()
    {
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        await model.AddPathsAsync([Sample("id.heic")]);
        var card = Get(model, DestinationKind.FormatResize);
        window.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem = card;
        Assert.Equal("High quality", card.Description);
        Assert.False(card.SizeProblem || card.PixelProblem);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "id_converted.jpg")));

        card.SizeUnit = "KB";
        card.SizeText = "300";
        card.Resolution = "Custom";
        card.WidthText = "240";
        Assert.Equal((300_000, new PictureLimit(Width: 240)), (card.LimitBytes!.Value, card.PickedResolution));
        Assert.Equal("High quality, under 300 KB each, up to 240 pixels wide", card.Description);
        Assert.Equal(FileState.Waiting, model.Files[0].State); // The new limits need a new file.
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "id_resized.jpg")));

        card.SizeText = "lots";
        card.HeightText = "-5";
        Assert.True(card.SizeProblem && card.PixelProblem);
        Assert.Equal((300_000, new PictureLimit(Width: 240)), (card.LimitBytes!.Value, card.PickedResolution));
        card.ShowSavedSize();
        Assert.Equal(("300", "KB", "240", ""), (card.SizeText, card.SizeUnit, card.WidthText, card.HeightText));

        card = Get(new MainViewModel(AppSettings.Load(path)), DestinationKind.FormatResize); // As if opened again.
        Assert.Equal(("300", "240"), (card.SizeText, card.WidthText));
        card.SizeText = card.WidthText = "";
        Assert.Null(card.LimitBytes);
        Assert.Null(card.PickedResolution);
    }

    [AvaloniaFact]
    public void Card_settings_change_the_card_and_are_remembered()
    {
        var path = Path.Combine(_folder, "settings.json");
        var model = new MainViewModel(AppSettings.Load(path));
        Get(model, DestinationKind.Everywhere).Quality = "Highest";
        Get(model, DestinationKind.Email).SizeText = "7.5";
        Get(model, DestinationKind.Email).SizeText = ""; // An email always needs a limit.
        Assert.True(Get(model, DestinationKind.Email).SizeProblem);
        var email = Get(model, DestinationKind.Email);
        Assert.Equal(("Automatic", "MP4 Video"), (email.Format, email.VideoKind)); // What it did before there was a choice.
        Assert.Equal(["Automatic", "Original", "JPG"], email.FormatNames);
        Assert.Equal(["Original", "MP4 Video"], email.VideoKindNames);
        (email.Format, email.VideoKind) = ("Original", "Original");
        Assert.True(email.KeepsPhotoFormat && email.KeepsVideoFormat);
        email.Format = "JPG";
        Assert.False(email.KeepsPhotoFormat);
        Assert.Equal([PhotoFormat.Jpeg], email.Destination.AcceptedAsIs);
        Get(model, DestinationKind.FormatResize).Format = "WebP";
        Get(model, DestinationKind.FormatResize).Quality = "Low";

        model = new MainViewModel(AppSettings.Load(path)); // As if the app was opened again.
        Assert.Equal("Highest", Get(model, DestinationKind.Everywhere).Quality);
        Assert.Equal(7_500_000, Get(model, DestinationKind.Email).LimitBytes);
        Assert.Equal(("JPG", "Original"), (Get(model, DestinationKind.Email).Format, Get(model, DestinationKind.Email).VideoKind));
        var format = Get(model, DestinationKind.FormatResize);
        Assert.Equal("Low quality", format.Description);
        format.Format = "PNG";
        Assert.True(format.AsksQuality); // For videos.
        Assert.Contains("PNG keeps every detail", format.Hint);
        Assert.Equal("", format.Description); // PNG keeps every detail, and its name is in the list below.
        format.VideoKind = "GIF Without Sound";
        format.SoundKind = "WAV"; // Quality still matters for MP3.
        Assert.False(format.AsksQuality);
    }

    [AvaloniaFact]
    public async Task Each_site_has_its_own_settings_and_is_remembered()
    {
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        var social = Get(model, DestinationKind.Social);
        Assert.Equal(("Discord", "Discord Plan", "Under 19 MB each"), (social.Site, social.ChoiceTitle, social.Description));
        Assert.Contains("Telegram", social.SiteNames);
        Assert.Contains("X (formerly Twitter)", social.SiteNames);
        var cog = window.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is not null && b.DataContext == social);
        var sites = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.IsEffectivelyVisible && c.DataContext == social);

        social.Choice = "Nitro Basic (50 MB)";
        Assert.Equal(49_000_000, social.LimitBytes);
        cog.Flyout!.ShowAt(cog);
        Dispatcher.UIThread.RunJobs();
        var panel = (DestinationSettingsView)((Flyout)cog.Flyout).Content!;
        var choices = panel.GetVisualDescendants().OfType<ComboBox>().First();
        Assert.Equal("Nitro Basic (50 MB)", choices.SelectedItem);
        cog.Flyout.Hide();

        // Picking a site in the list also picks the card.
        sites.SelectedItem = "Instagram";
        Dispatcher.UIThread.RunJobs();
        Assert.Same(social, model.SelectedDestination);
        Assert.Equal(("Instagram Settings", "Photo Width", "Photos under 8 MB, videos under 300 MB"), (social.SettingsName, social.ChoiceTitle, social.Description));
        cog.Flyout.ShowAt(cog);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Up to 1440 Pixels", choices.SelectedItem);
        Assert.Equal(["Up to 1440 Pixels", "Up to 1080 Pixels"], choices.Items);
        choices.SelectedItem = "Up to 1080 Pixels";
        Assert.Equal(new PictureLimit(Width: 1080), social.Destination.MaxPicture);
        social.Quality = "Highest";
        Capture(window, "card-Instagram");
        cog.Flyout.Hide();

        sites.SelectedItem = "X (formerly Twitter)";
        Dispatcher.UIThread.RunJobs();
        cog.Flyout.ShowAt(cog);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("X Account", "Free"), (social.ChoiceTitle, social.Choice));
        Assert.Equal(("High", "Photos under 5 MB, videos under 512 MB"), (social.Quality, social.Description));
        Capture(window, "card-X");
        cog.Flyout.Hide();

        await model.AddPathsAsync([Sample("example.heic")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "example_x.jpg")));

        (_, model) = Open(AppSettings.Load(path)); // As if the app was opened again.
        social = Get(model, DestinationKind.Social);
        Assert.Equal("X (formerly Twitter)", social.Site);
        social.Site = "Instagram";
        Assert.Equal(("Up to 1080 Pixels", "Highest"), (social.Choice, social.Quality));
        social.Site = "Discord";
        Assert.Equal("Nitro Basic (50 MB)", social.Choice);
    }

    [AvaloniaTheory]
    [InlineData("Discord", "Nitro (1 GB)", "Under 990 MB each")]
    [InlineData("Telegram", "Photo or Video", "Photos under 10 MB, videos under 2 GB")]
    [InlineData("Telegram", "File (Full Size)", "Videos under 2 GB")]
    [InlineData("Telegram", "Sticker", "Stickers under 512 KB, videos under 256 KB")]
    [InlineData("Facebook", null, "Photos under 10 MB")]
    [InlineData("X (formerly Twitter)", "Free", "Photos under 5 MB, videos under 512 MB")]
    [InlineData("X (formerly Twitter)", "Premium", "Photos under 5 MB, videos under 15.9 GB")]
    [InlineData("WhatsApp", null, "Photos under 5 MB, videos under 64 MB")]
    [InlineData("Reddit", null, "Photos under 20 MB, videos under 990 MB")]
    [InlineData("Bluesky", null, "Photos under 2 MB, videos under 300 MB")]
    [InlineData("TikTok", null, "Photos under 20 MB, videos under 4 GB")]
    [InlineData("Snapchat", null, "Videos under 990 MB")]
    [InlineData("LinkedIn", null, "Photos under 5 MB, videos under 4.99 GB")]
    public void The_card_says_how_large_photos_and_videos_can_be(string site, string? choice, string limits)
    {
        var (window, model) = Open();
        var social = Get(model, DestinationKind.Social);
        social.Site = site;
        if (choice is not null)
            social.Choice = choice;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(limits, social.Description);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == limits);
        Capture(window, $"limits-{site.Split(' ')[0]}-{choice?.Split(' ')[0]}");
    }

    [AvaloniaFact]
    public void Every_setting_can_be_reached_in_a_small_window()
    {
        var (window, model) = Open();
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Dispatcher.UIThread.RunJobs();
        var card = model.Destinations.Single(d => d.Kind == DestinationKind.FormatResize);
        card.ShowsAdvanced = true;
        var cog = window.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is not null && b.DataContext == card);
        cog.Flyout!.ShowAt(cog);
        Dispatcher.UIThread.RunJobs();
        var panel = (DestinationSettingsView)((Flyout)cog.Flyout).Content!;
        var scroller = panel.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Capture(window, "card-small-window");
        Assert.InRange(panel.PointToScreen(default).Y, window.PointToScreen(default).Y, int.MaxValue);
        Assert.True(panel.PointToScreen(new(0, panel.Bounds.Height)).Y <= window.PointToScreen(new(0, window.Bounds.Height)).Y);
        Assert.Equal(scroller.Extent.Height, scroller.Offset.Y + scroller.Viewport.Height, 1.0);
        cog.Flyout.Hide();
    }

    [AvaloniaFact]
    public void Every_card_has_a_cog_that_opens_its_settings()
    {
        var (window, model) = Open();
        var cogs = window.GetVisualDescendants().OfType<Button>().Where(b => b.Flyout is not null).ToList();
        Assert.Equal(model.Destinations.Count, cogs.Count);
        foreach (var cog in cogs)
        {
            cog.Flyout!.ShowAt(cog);
            Dispatcher.UIThread.RunJobs();
            var card = Assert.IsType<DestinationCard>(cog.DataContext);
            Capture(window, "card-" + card.Kind);
            var panel = (DestinationSettingsView)((Flyout)cog.Flyout).Content!;
            Assert.Same(card, panel.DataContext);
            if (card.AsksPicture)
            {
                // With everything showing, the panel scrolls instead of growing out of the screen.
                (card.Shape, card.Resolution) = ("Custom", "Custom");
                (card.RatioWidthText, card.RatioHeightText) = ("3", "2");
                Dispatcher.UIThread.RunJobs();
                Capture(window, $"card-{card.Kind}-custom");
                Assert.InRange(panel.Bounds.Height, 200, 560);
                (card.Shape, card.Resolution) = ("Original", "Original");
            }
            cog.Flyout.Hide();
        }
        // Opening the panels must not change anything.
        Assert.Equal("Under 19 MB each", Get(model, DestinationKind.Social).Description);
        Assert.Equal("High quality", Get(model, DestinationKind.FormatResize).Description);
    }

    [AvaloniaFact]
    public void Advanced_video_choices_follow_the_format_and_are_remembered()
    {
        var path = Path.Combine(_folder, "settings", "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        var card = Get(model, DestinationKind.FormatResize);
        var cog = window.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is not null && b.DataContext == card);
        cog.Flyout!.ShowAt(cog);
        card.ShowsAdvanced = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["H.264", "H.265", "AV1"], card.EncodingNames.Select(n => n.Split(' ')[0]));
        card.Encoding = card.EncodingNames[2];
        card.FrameRate = "30";
        card.MegabitsText = "2.5";
        Assert.Equal((VideoEncoding.Av1, 30.0, 2_500_000L), (card.PickedEncoding, card.PickedFrameRate, card.PickedVideoRate));
        Capture(window, "card-advanced");
        cog.Flyout.Hide();

        (window, model) = Open(AppSettings.Load(path));
        card = Get(model, DestinationKind.FormatResize);
        Assert.Equal((VideoEncoding.Av1, 30.0, 2_500_000L), (card.PickedEncoding, card.PickedFrameRate, card.PickedVideoRate));
        card.VideoKind = card.VideoKindNames.Single(n => n.StartsWith("MP3"));
        Assert.False(card.AsksAdvanced);
        Assert.Null(card.PickedEncoding);

        var social = Get(model, DestinationKind.Social);
        Assert.Equal(["Automatic", "JPG", "PNG", "WebP"], social.FormatNames);
        Assert.Equal("Automatic", social.Format);
        social.Format = "WebP";
        Assert.Equal(PhotoFormat.WebP, social.PickedFormat);
        Assert.Equal("WebP", Get(Open(AppSettings.Load(path)).Model, DestinationKind.Social).Format);
    }

    [AvaloniaFact]
    public async Task A_file_that_cant_be_opened_gives_details_to_copy()
    {
        var (window, model) = Open();
        var broken = Path.Combine(_folder, "IMG_1.MOV");
        File.WriteAllBytes(broken, [0, 0, 0, 20, .. "ftypqt  "u8, .. new byte[8], 0, 1, 0, 0, .. "mdat"u8, 1, 2, 3]);
        await model.AddPathsAsync([broken, Sample("a.heic")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.StartsWith("Part of this video is missing", model.Files[0].Status);
        Assert.Null(model.Files[1].Details);
        window.UpdateLayout();
        var copy = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content is "Copy Details");
        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("Copied", copy.Content);
        var text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!);
        Assert.Contains("moov atom not found", text);
        Assert.DoesNotContain("IMG_1", text);
        Capture(window, "6-details");
    }

    [AvaloniaFact]
    public async Task A_photo_that_shows_in_full_can_still_get_the_best_shape()
    {
        var (window, model) = Open();
        var social = Get(model, DestinationKind.Social);
        model.SelectedDestination = social;
        social.Site = "Instagram";
        var path = Path.Combine(_folder, "wide.jpg");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 1200, 900))
            image.Write(path);
        await model.AddPathsAsync([path]);
        var file = model.Files[0];
        for (var i = 0; i < 400 && file.Sample is null; i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal((false, true, ShapeFix.LeaveAsIs), (file.NeedsFix, file.CanCropAnyway, file.Fix));
        Capture(window, "4-crop-offer");

        model.CropAnywayCommand.Execute(file);
        await model.CropPanel!.Loading;
        Assert.Equal(PictureShape.Exactly(3, 4), model.CropPanel.Shape);
        Capture(window, "4-crop-instagram");
        model.ClosePanelCommand.Execute(null);
        Assert.Equal((true, ShapeFix.Crop, "3:4 fills the most of the screen."), (file.NeedsFix, file.Fix, file.FixNote));
        Capture(window, "4-crop-chosen");

        // The choice was for Instagram.
        social.Site = "TikTok";
        Assert.Equal((false, true, ShapeFix.LeaveAsIs), (file.NeedsFix, file.CanCropAnyway, file.Fix));
        social.Site = "Discord";
        Assert.Equal((false, false), (file.NeedsFix, file.CanCropAnyway));
        social.Site = "Instagram";
        model.CropAnywayCommand.Execute(file);
        await model.ConvertCommand.ExecuteAsync(null);
        using var output = new ImageMagick.MagickImage(file.OutputPath!);
        Assert.Equal((675u, 900u), (output.Width, output.Height));
    }

    [AvaloniaFact]
    public async Task Files_can_be_ordered_and_combined_into_one_pdf()
    {
        var (window, model) = Open();
        var card = Get(model, DestinationKind.FormatResize);
        model.SelectedDestination = card;
        var clip = Path.Combine(_folder, "clip.gif");
        using (var frame = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 64, 64))
            frame.Write(clip);
        await model.AddPathsAsync([Sample("one.heic"), Sample("two.heic"), clip]);
        Assert.All(model.Files, f => Assert.False(f.CanMove));
        window.UpdateLayout();
        window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.IsEffectivelyVisible && b.Content is "Combine into One PDF").IsChecked = true;
        Assert.Equal(("PDF", "One PDF, high quality"), (card.Format, card.Description));
        Assert.Equal([true, true, false], model.Files.Select(f => f.CanMove));
        model.MoveUpCommand.Execute(model.Files[1]);
        Assert.Equal(["two.heic", "one.heic", "clip.gif"], model.Files.Select(f => f.Name));
        Capture(window, "4-pdf-order");
        await model.ConvertCommand.ExecuteAsync(null);
        var pdf = Path.Combine(_folder, "two_combined.pdf");
        Assert.True(File.Exists(pdf));
        Assert.Equal([pdf, pdf], model.Files.Take(2).Select(f => f.OutputPath));
        Assert.StartsWith("2 files are ready in two_combined.pdf", model.Notice);
        Capture(window, "4-pdf-combined");

        var cog = window.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is not null && b.DataContext == card);
        cog.Flyout!.ShowAt(cog);
        Dispatcher.UIThread.RunJobs();
        Capture(window, "card-pdf");
        cog.Flyout.Hide();
        card.Format = "PNG"; // Pictures can't be combined.
        Assert.False(card.Combine);

        // The PDF opens again, and its pages become pictures.
        await model.AddPathsAsync([pdf]);
        model.OpenPreviewCommand.Execute(model.Files[^1]);
        await model.PreviewPanel!.Loading;
        Assert.Null(model.PreviewPanel.Problem);
        model.ClosePanelCommand.Execute(null);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "two_combined_converted pages")).Length);
        Capture(window, "4-pdf-pages");
    }

    [AvaloniaFact]
    public async Task Sound_can_be_trimmed_and_converted()
    {
        var (window, model) = Open();
        var memo = Path.Combine(_folder, "memo.wav");
        VideoTool.Run(["-f", "lavfi", "-i", "sine=d=8,volume='0.1+0.1*t':eval=frame", memo], TestContext.Current.CancellationToken);
        await model.AddPathsAsync([memo]);
        var file = model.Files[0];
        for (var i = 0; i < 400 && file.Sample is null; i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal((true, false), (file.CanTrim, file.CanPreview));
        Assert.Contains("→ about", file.Status);
        model.OpenTrimCommand.Execute(file);
        await model.TrimPanel!.Loading;
        Assert.Equal((10, true), (model.TrimPanel.Strip.Count, model.TrimPanel.Frame is not null));
        file.TrimStart = "0:02";
        file.TrimEnd = "0:05";
        Capture(window, "4-trim-sound");
        model.ClosePanelCommand.Execute(null);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.InRange(new FileInfo(Path.Combine(_folder, "memo.mp3")).Length, 68_000, 78_000); // Three seconds.
        Capture(window, "4-sound");
    }

    [AvaloniaFact]
    public async Task Documents_can_be_converted()
    {
        var (window, model) = Open();
        File.WriteAllText(Path.Combine(_folder, "budget.csv"), "Day,Cost\n2026-12-23,5\n");
        File.WriteAllText(Path.Combine(_folder, "notes.md"), "# Notes\n\nHello");
        File.WriteAllBytes(Path.Combine(_folder, "locked.docx"), [0xD0, 0xCF, 0x11, 0xE0]);
        await model.AddPathsAsync([Path.Combine(_folder, "budget.csv"), Path.Combine(_folder, "notes.md"), Path.Combine(_folder, "locked.docx")]);
        var card = model.Destinations.Single(d => d.Kind == DestinationKind.FormatResize);
        model.SelectedDestination = card;
        card.TextKind = "EPUB";
        Assert.Equal((SheetFormat.Excel, TextFormat.Epub), (card.PickedSheetFormat, card.PickedTextFormat));
        Assert.All(model.Files, f => Assert.False(f.CanPreview));
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "budget_converted.xlsx")));
        Assert.True(File.Exists(Path.Combine(_folder, "notes_converted.epub")));
        Assert.Contains("password", model.Files[2].Status);
        Capture(window, "5-documents");
        model.Files[2].Finish(ConversionResult.Fail("This needs Microsoft Word or LibreOffice on this PC. LibreOffice is free. Install it, then convert this file.") with { Link = "https://www.libreoffice.org" });
        Capture(window, "5-office");
    }

    [AvaloniaFact]
    public void System_is_the_last_settings_category_before_about()
    {
        var (window, model) = Open();
        model.OpenSettingsCommand.Execute(null);
        model.ShowSystemCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((true, false), (model.ShowsSystem, model.ShowsAbout));
        Capture(window, "9-settings-system");
        model.ShowAboutCommand.Execute(null);
        Assert.Equal((false, true), (model.ShowsSystem, model.ShowsAbout));
    }

    [AvaloniaFact]
    public async Task Feedback_opens_an_email_and_copies_the_screenshot()
    {
        var (window, model) = Open();
        await model.AddPathsAsync([Sample("IMG_4021.HEIC")]);
        var opened = new List<string>();
        var works = true;
        model.Feedback.OpenLink = link =>
        {
            opened.Add(link);
            return works;
        };
        model.OpenSettingsCommand.Execute(null);
        model.ShowFeedbackCommand.Execute(null);
        Assert.Equal((true, false, false), (model.ShowsFeedback, model.ShowsGeneral, model.ShowsAbout));
        Capture(window, "9-settings-feedback");

        // Without a screenshot, which is off at first.
        Assert.False(model.Feedback.AddsScreenshot);
        await model.Feedback.WriteEmailCommand.ExecuteAsync(null);
        var link = new Uri(opened.Single());
        Assert.StartsWith("mailto:saxwesupport@proton.me?subject=WorksThere%20feedback&body=%0D%0A", opened[0]);
        Assert.EndsWith("WorksThere " + model.Version.Replace("V", "v"), Uri.UnescapeDataString(link.Query));
        Assert.DoesNotContain("Ctrl+V", Uri.UnescapeDataString(link.Query));
        Assert.Null(await window.Clipboard!.TryGetBitmapAsync());

        // With one. It's the main screen, without the settings that cover it.
        model.Feedback.AddsScreenshot = true;
        Capture(window, "9-settings-feedback-screenshot");
        Assert.Equal(window.ClientSize, model.Feedback.Screenshot!.Size);
        if (Environment.GetEnvironmentVariable("WORKSTHERE_SCREENSHOTS") is { Length: > 0 } folder)
            model.Feedback.Screenshot.Save(Path.Combine(folder, "9-feedback-attached.png"), PngBitmapEncoderOptions.Default);
        await model.Feedback.WriteEmailCommand.ExecuteAsync(null);
        Assert.Contains("press Ctrl+V to add the screenshot", Uri.UnescapeDataString(opened[1]));
        Assert.Contains("press Ctrl+V", model.Feedback.Status);
        Assert.Equal(model.Feedback.Screenshot.PixelSize, (await window.Clipboard!.TryGetBitmapAsync())?.PixelSize);
        Capture(window, "9-settings-feedback-sent");

        // No email app on the PC.
        works = false;
        await model.Feedback.WriteEmailCommand.ExecuteAsync(null);
        Assert.Contains("address below", model.Feedback.Status);
        await model.Feedback.CopyAddressCommand.ExecuteAsync(null);
        Assert.Equal("saxwesupport@proton.me", await window.Clipboard!.TryGetTextAsync());

        model.Feedback.AddsScreenshot = false;
        Assert.Null(model.Feedback.Screenshot);
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void Feedback_screenshot_is_whole_on_every_screen(double scaling)
    {
        var (window, model) = Open();
        window.SetRenderScaling(scaling);
        Dispatcher.UIThread.RunJobs();
        model.Feedback.AddsScreenshot = true;
        var picture = model.Feedback.Screenshot!;
        Assert.Equal(PixelSize.FromSize(window.ClientSize, scaling), picture.PixelSize);

        // The same as what the window shows.
        using var expected = new MemoryStream();
        window.CaptureRenderedFrame()!.Save(expected, PngBitmapEncoderOptions.Default);
        using var actual = new MemoryStream();
        picture.Save(actual, PngBitmapEncoderOptions.Default);
        using var one = new ImageMagick.MagickImage(expected.ToArray());
        using var two = new ImageMagick.MagickImage(actual.ToArray());
        Assert.InRange(one.Compare(two, ImageMagick.ErrorMetric.RootMeanSquared), 0, 0.03);

        // Otherwise the page shows only a corner of it.
        Assert.Equal(picture.PixelSize.ToSize(1), picture.Size);
    }

    [AvaloniaFact]
    public async Task Another_picture_can_be_chosen_for_feedback()
    {
        var feedback = new FeedbackViewModel("Version 1.2.3") { Window = new PictureWindow(_folder) };
        feedback.AddsScreenshot = true;
        var path = Path.Combine(_folder, "chosen.png");

        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Green, 5120, 2000))
            image.Write(path);
        await feedback.ChoosePictureCommand.ExecuteAsync(null);
        Assert.True(feedback.IsChosen);
        Assert.Equal(new PixelSize(2560, 1000), feedback.Screenshot!.PixelSize); // Made smaller.

        // A file that isn't a picture changes nothing.
        File.WriteAllText(path, "not a picture");
        await feedback.ChoosePictureCommand.ExecuteAsync(null);
        Assert.Contains("couldn't be opened", feedback.Status);
        Assert.Equal(new PixelSize(2560, 1000), feedback.Screenshot.PixelSize);

        // Neither does closing the list of files.
        File.Delete(path);
        await feedback.ChoosePictureCommand.ExecuteAsync(null);
        Assert.Null(feedback.Status);
        Assert.True(feedback.IsChosen);
        feedback.UseWindowCommand.Execute(null);
        Assert.False(feedback.IsChosen);
    }

    private sealed class PictureWindow(string folder) : IFeedbackWindow
    {
        public Bitmap? TakePicture() => null;
        public Task<Stream?> ChoosePictureAsync() =>
            Task.FromResult<Stream?>(Path.Combine(folder, "chosen.png") is var path && File.Exists(path) ? File.OpenRead(path) : null);
        public Task<bool> CopyAsync(Bitmap picture) => Task.FromResult(true);
        public Task<bool> CopyAsync(string text) => Task.FromResult(true);
    }

    [AvaloniaFact]
    public async Task File_name_choice_is_used_and_remembered()
    {
        var path = Path.Combine(_folder, "settings", "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        Assert.True(model.UsesFullNames);

        model.OpenSettingsCommand.Execute(null);
        Capture(window, "9-settings");
        window.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.GroupName == "Names").ElementAt(1).IsChecked = true;
        Assert.True(model.UsesShortNames);
        Assert.False(model.UsesFullNames);
        model.CloseSettingsCommand.Execute(null);

        (_, model) = Open(AppSettings.Load(path)); // As if the app was opened again.
        Assert.True(model.UsesShortNames);
        model.SelectedDestination = Get(model, DestinationKind.Social);
        model.RemoveMetadata = true;
        await model.AddPathsAsync([Sample("example.heic")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "example_di_nm.jpg")));

        model.UsesOriginalNames = true;
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "example.jpg")));
    }

    [AvaloniaFact]
    public async Task Photos_can_go_to_the_pictures_folder_instead()
    {
        var path = Path.Combine(_folder, "settings.json");
        var pictures = Path.Combine(_folder, "Pictures", "WorksThere");
        var model = new MainViewModel(AppSettings.Load(path), picturesFolder: pictures);
        await model.AddPathsAsync([Sample("originals/a.heic")]);

        Assert.True(model.SavesToOriginalFolder);
        Assert.Contains("next to the originals", model.SaveNote);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "originals", "a.jpg")));

        model.SavesToPictures = true;
        Assert.False(model.SavesToOriginalFolder);
        Assert.Contains("Pictures", model.SaveNote);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(pictures, "a.jpg")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "originals")).Length);
        Assert.True(AppSettings.Load(path).SaveToPictures);
    }

    [AvaloniaFact]
    public void Right_click_switch_is_remembered_only_if_windows_allows_it()
    {
        var path = Path.Combine(_folder, "settings.json");
        var allowed = false;
        var model = new MainViewModel(AppSettings.Load(path), _ => allowed);
        Assert.True(model.UsesExplorerMenu);

        model.UsesExplorerMenu = false;
        Assert.True(model.ExplorerMenuFailed);
        Assert.True(model.UsesExplorerMenu);

        allowed = true;
        model.UsesExplorerMenu = false;
        Assert.False(model.ExplorerMenuFailed);
        Assert.False(AppSettings.Load(path).ExplorerMenu);
        model.UsesExplorerMenu = true;
        Assert.True(AppSettings.Load(path).ExplorerMenu);
    }

    [AvaloniaFact]
    public async Task Right_click_entry_is_added_at_first_and_stays_off_once_turned_off()
    {
        var path = Path.Combine(_folder, "settings.json");
        // Up to version 1.0.0, "off" was saved along with any other choice.
        File.WriteAllText(path, """{ "ExplorerMenu": false, "SaveToPictures": true }""");
        var added = new List<bool>();
        MainViewModel Open() => new(AppSettings.Load(path), _ => true, setMainMenu: on =>
        {
            added.Add(on);
            return Task.FromResult(on);
        });

        var model = Open();
        await model.MainMenuWork;
        Assert.True(model.SavesToPictures);
        Assert.True(model.UsesExplorerMenu);
        Assert.Equal([true], added);

        model.UsesExplorerMenu = false;
        await model.MainMenuWork;
        model = Open();
        await model.MainMenuWork;
        Assert.False(model.UsesExplorerMenu);
        Assert.Equal([true, false], added);
    }

    [Fact]
    public void Right_click_entry_can_be_added_and_removed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "File Explorer is only on Windows.");
        if (!OperatingSystem.IsWindows())
            return;
        const string root = @"Software\WorksThereTests";
        var current = Microsoft.Win32.Registry.CurrentUser;
        try
        {
            using (var other = current.CreateSubKey(root + @"\.jpg\shell\SomeOtherApp")) { }
            Assert.True(ExplorerMenu.Set(true, @"C:\My Apps\WorksThere.exe", root));
            foreach (var extension in PhotoFormats.Extensions.Concat(VideoFormats.Extensions))
            {
                using var command = current.OpenSubKey($@"{root}\{extension}\shell\WorksThere.Open\command");
                Assert.Equal("\"C:\\My Apps\\WorksThere.exe\" \"%1\"", command!.GetValue(""));
            }

            Assert.True(ExplorerMenu.Set(false, "", root));
            Assert.True(ExplorerMenu.Set(false, "", root)); // Already gone is fine.
            foreach (var extension in PhotoFormats.Extensions.Concat(VideoFormats.Extensions))
                Assert.Null(current.OpenSubKey($@"{root}\{extension}\shell\WorksThere.Open"));
            Assert.NotNull(current.OpenSubKey(root + @"\.jpg\shell\SomeOtherApp"));
        }
        finally
        {
            current.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public async Task Later_copies_hand_their_photos_to_the_first()
    {
        var name = "WorksThereTest" + Guid.NewGuid().ToString("N")[..8];
        var received = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var first = new SingleInstance(name);
        Assert.True(first.Start([]));

        // Some arrive before the window is ready and some after, all at once like File Explorer does it.
        async Task Send(int from) => await Task.WhenAll(Enumerable.Range(from, 10).Select(i => Task.Run(() =>
        {
            using var later = new SingleInstance(name);
            Assert.False(later.Start([Path.Combine(_folder, $"photo {i} é.heic")]));
        })));
        await Send(0);
        first.OnReceived(paths => { foreach (var path in paths) received.Add(path); });
        await Send(10);

        for (var i = 0; i < 100 && received.Count < 20; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(20, received.Distinct().Count());
        Assert.Contains(Path.Combine(_folder, "photo 13 é.heic"), received);
    }

    [AvaloniaFact]
    public async Task Photos_from_explorer_wait_for_a_running_conversion()
    {
        var (_, model) = Open();
        await model.OpenPathsAsync([Sample("a.heic")]);
        model.OpenSettingsCommand.Execute(null);
        var converting = model.ConvertCommand.ExecuteAsync(null);
        await model.OpenPathsAsync([Sample("b.heic")]);
        Assert.False(model.ShowsSettings);
        await converting;

        Assert.Equal(["a.heic", "b.heic"], model.Files.Select(f => f.Name));
        Assert.Equal(FileState.Done, model.Files[0].State);
        Assert.Equal("Convert 1 File", model.ConvertLabel);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"NameStyle":99}""")]
    [InlineData("""{"ResizeLimitBytes":-5}""")]
    [InlineData("""{"Format":"Heic"}""")]
    [InlineData("""{"Site":"Elsewhere"}""")]
    [InlineData("""{"SiteChoices":null}""")]
    [InlineData("""{"EverywhereQuality":"Tiny"}""")]
    [InlineData("""{"FormatVideos":"Sticker"}""")]
    [InlineData("""{"MetadataKinds":0}""")]
    [InlineData("""{"Pictures":null}""")]
    [InlineData("""{"Pictures":{"X":null}}""")]
    [InlineData("""{"Pictures":{"X":{"RatioWidth":0}}}""")]
    [InlineData("""{"Pictures":{"X":{"Width":0}}}""")]
    public void Damaged_settings_fall_back_to_the_defaults(string content)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, content);
        Assert.Equal(NameStyle.Full, AppSettings.Load(path).NameStyle);
    }

    [Fact]
    public void Choices_from_version_0_1_3_still_work()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{"NameStyle":"Short","AnyPcQuality":"Smaller"}""");
        var settings = AppSettings.Load(path);
        Assert.Equal((NameStyle.Short, PhotoQuality.Medium), (settings.NameStyle, settings.EverywhereQuality));
    }

    [AvaloniaFact]
    public async Task Videos_and_photos_convert_together_and_show_their_sizes()
    {
        var clip = Path.Combine(_folder, "clip.mkv");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=4", "-c:v", "libvpx", clip], TestContext.Current.CancellationToken);
        var (window, model) = Open();
        await model.AddPathsAsync([Sample("a.heic"), clip]);
        Assert.Equal("Convert 2 Files", model.ConvertLabel);
        Assert.EndsWith("KB", model.Files[0].Status); // The size now shows at once.
        for (var i = 0; i < 200 && model.Files.Any(f => !f.Status.Contains("→ about")); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.All(model.Files, f => Assert.Matches(@"^[\d.,]+ [KM]B → about [\d.,]+ [KM]B$", f.Status));
        Capture(window, "2-sizes");

        // The estimates follow the choices without looking at the files again.
        var before = model.Files[0].Status;
        model.SelectedDestination.Quality = "Low";
        Assert.NotEqual(before, model.Files[0].Status);

        var social = Get(model, DestinationKind.Social);
        model.SelectedDestination = social;
        Assert.True(social.AsksVideoKind);
        social.VideoKind = "GIF Without Sound";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal("2 files converted.", model.Notice);
        Assert.True(File.Exists(Path.Combine(_folder, "a_discord.jpg")));
        Assert.True(File.Exists(Path.Combine(_folder, "clip_discord.gif")));
        Assert.Matches(@"^[\d.,]+ [KM]B → [\d.,]+ [KM]B, saved as clip_discord.gif", model.Files[1].Status);
        Capture(window, "3-sizes-done");
        social.Site = "Telegram";
        Assert.False(social.AsksVideoKind);
        Assert.Equal(VideoFormat.Mp4, social.PickedVideoFormat);
    }

    [AvaloniaFact]
    public async Task A_photo_that_doesnt_fit_a_site_gets_its_own_choice()
    {
        // The sample is 3:4, which X shows in full.
        var tall = Path.Combine(_folder, "tall.png");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 600, 1200))
            image.Write(tall);
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        var social = Get(model, DestinationKind.Social);
        social.Site = "X (formerly Twitter)";
        await model.AddPathsAsync([Sample("a.heic"), tall]);
        for (var i = 0; i < 200 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal([false, true], model.Files.Select(f => f.NeedsFix));
        Assert.EndsWith("right format and size", model.Files[1].Status); // Nothing is cropped unasked.
        Assert.Equal("X would crop this.", model.Files[1].FixNote);

        model.Files[1].FixName = "Add Borders";
        Assert.Contains("→ about", model.Files[1].Status);
        Capture(window, "4-shape");
        await model.ConvertCommand.ExecuteAsync(null);
        using (var bordered = new ImageMagick.MagickImage(Path.Combine(_folder, "tall_x.jpg")))
            Assert.Equal((900u, 1200u), (bordered.Width, bordered.Height));

        model.Files[1].FixName = "Crop"; // A new choice makes it ready again.
        Assert.NotNull(model.CropPanel); // Choosing it asks where.
        model.ClosePanelCommand.Execute(null);
        Assert.Equal(FileState.Waiting, model.Files[1].State);
        await model.ConvertCommand.ExecuteAsync(null);
        using (var cropped = new ImageMagick.MagickImage(Path.Combine(_folder, "tall_x (2).jpg")))
            Assert.Equal((600u, 800u), (cropped.Width, cropped.Height));

        social.Shape = "4:5";
        Assert.All(model.Files, f => Assert.True(f.NeedsFix));
        Assert.Equal(["Crop", "Crop"], model.Files.Select(f => f.FixName));
        Assert.Equal("4:5", Get(new MainViewModel(AppSettings.Load(path)), DestinationKind.Social).Shape);
        social.Site = "Discord";
        Assert.All(model.Files, f => Assert.False(f.NeedsFix));
        Assert.Equal("Original", social.Shape);
    }

    [AvaloniaFact]
    public async Task A_crop_can_be_moved_and_resized()
    {
        // Red on the left, green in the middle, blue on the right. All of it is 1200 × 600.
        var wide = Path.Combine(_folder, "wide.png");
        using (var strip = new ImageMagick.MagickImageCollection
        {
            new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 400, 600),
            new ImageMagick.MagickImage(ImageMagick.MagickColors.Lime, 400, 600),
            new ImageMagick.MagickImage(ImageMagick.MagickColors.Blue, 400, 600),
        })
        using (var image = strip.AppendHorizontally())
            image.Write(wide);
        var (window, model) = Open();
        await model.AddPathsAsync([wide]);
        for (var i = 0; i < 200 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        var file = model.Files[0];
        Get(model, DestinationKind.Everywhere).Shape = "1:1";
        Assert.Null(model.CropPanel); // Only a file's own choice opens it.
        Assert.True(file.CanPlaceCrop);
        model.OpenCropCommand.Execute(file);
        var panel = model.CropPanel!;
        await panel.Loading;
        window.UpdateLayout();
        var box = window.GetVisualDescendants().OfType<CropBox>().First(b => b.IsEffectivelyVisible);
        (Point From, Rect Picture, Rect Frame) Now()
        {
            var (picture, frame) = box.Layout();
            var at = box.TranslatePoint(default, window)!.Value;
            return (at, picture.Translate(at), frame.Translate(at));
        }
        void Drag(Point from, Point to)
        {
            window.MouseDown(from, Avalonia.Input.MouseButton.Left);
            window.MouseMove((from + to) / 2);
            window.MouseMove(to);
            window.MouseUp(to, Avalonia.Input.MouseButton.Left);
        }
        Assert.Equal(Now().Picture.Center.X, Now().Frame.Center.X, 1);
        Assert.Equal(Now().Picture.Height, Now().Frame.Height, 1);

        // Far past the right edge, where it has to stop.
        Drag(Now().Frame.Center, Now().Frame.Center + new Point(900, 300));
        Assert.Equal(Now().Picture.Right, Now().Frame.Right, 1);
        var before = Now().Frame;

        // The bottom left corner moves and the top right one stays. The shape stays too.
        Drag(before.BottomLeft, before.BottomLeft + new Point(before.Width / 2, -before.Height / 2));
        var half = Now().Frame;
        Assert.Equal((before.Right, before.Top), (half.Right, half.Top));
        Assert.Equal(before.Width / 2, half.Width, 1);
        Assert.Equal(half.Width, half.Height, 1);
        Assert.Equal(50, panel.Percent);
        Capture(window, "4-crop");
        window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
        Assert.Null(model.CropPanel);
        await model.ConvertCommand.ExecuteAsync(null);
        using (var result = new ImageMagick.MagickImage(Path.Combine(_folder, "wide_resized.jpg")))
        {
            Assert.Equal((300u, 300u), (result.Width, result.Height));
            using var pixels = result.GetPixels();
            Assert.True(pixels.GetPixel(150, 150).ToColor()!.B > 200);
        }

        // Stretching a corner stops at the edge, and the slider keeps the middle where it can.
        model.OpenCropCommand.Execute(file);
        await model.CropPanel!.Loading;
        window.UpdateLayout();
        Drag(Now().Frame.BottomLeft, Now().Frame.BottomLeft + new Point(-900, 900));
        Assert.Equal(1, file.Crop!.Scale, 3);
        Assert.Equal(FileState.Waiting, file.State);
        model.CropPanel.Percent = 20;
        Assert.Equal(0.2, file.Crop.Scale, 3);
        model.CropPanel.ResetCommand.Execute(null);
        Assert.Equal(new CropPlace(), file.Crop);
        model.ClosePanelCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Free_crop_can_have_any_shape()
    {
        var clip = Path.Combine(_folder, "clip.mp4");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=640x360:d=1", "-pix_fmt", "yuv420p", clip], TestContext.Current.CancellationToken);
        var wide = Path.Combine(_folder, "wide.jpg");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 1200, 600))
        {
            using var blue = new ImageMagick.MagickImage(ImageMagick.MagickColors.Blue, 600, 600);
            image.Composite(blue, 600, 0, ImageMagick.CompositeOperator.Over);
            image.Write(wide);
        }
        var (window, model) = Open();
        await model.AddPathsAsync([wide, clip]);
        for (var i = 0; i < 200 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        var card = Get(model, DestinationKind.Everywhere);
        card.Shape = "1:1";
        var file = model.Files[0];
        file.Crop = new(0.2, 0.5, 0.5); // Chosen for a square, so the free frame starts over.
        model.Files[1].FixName = "Leave As Is";
        model.ClosePanelCommand.Execute(null);
        Assert.Equal(["Free Crop", "Custom"], card.ShapeNames.TakeLast(2));
        card.Shape = "Free Crop";
        Assert.Equal((false, false), (card.AsksRatio, card.AsksFix));
        Assert.All(model.Files, f =>
        {
            Assert.Equal((true, true, false), (f.NeedsFix, f.CanPlaceCrop, f.ChoosesFix));
            Assert.EndsWith("already works there", f.Status); // Until a part is chosen.
        });
        Capture(window, "4-crop-free-list");

        var cog = window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is Flyout { Content: DestinationSettingsView } && b.DataContext == card);
        cog.Flyout!.ShowAt(cog);
        window.UpdateLayout();
        Capture(window, "4-crop-free-settings");
        cog.Flyout.Hide();

        model.OpenCropCommand.Execute(file);
        await model.CropPanel!.Loading;
        window.UpdateLayout();
        var box = window.GetVisualDescendants().OfType<CropBox>().First(b => b.IsEffectivelyVisible);
        (Rect Picture, Rect Frame) Now()
        {
            var (picture, frame) = box.Layout();
            var at = box.TranslatePoint(default, window)!.Value;
            return (picture.Translate(at), frame.Translate(at));
        }
        void Drag(Point from, Point by)
        {
            window.MouseDown(from, Avalonia.Input.MouseButton.Left);
            window.MouseMove(from + by / 2);
            window.MouseMove(from + by);
            window.MouseUp(from + by, Avalonia.Input.MouseButton.Left);
        }
        void Same(Rect expected)
        {
            var frame = Now().Frame;
            Assert.Equal(expected.X, frame.X, 1);
            Assert.Equal(expected.Y, frame.Y, 1);
            Assert.Equal(expected.Right, frame.Right, 1);
            Assert.Equal(expected.Bottom, frame.Bottom, 1);
        }
        var all = Now().Picture;
        Same(all);

        // An edge moves alone, also when it's grabbed a little beside it and away from its middle.
        Drag(new(all.X + 5, all.Y + all.Height / 4), new(all.Width / 2, 40));
        Same(new(all.Center.X, all.Y, all.Width / 2, all.Height));
        Drag(new(all.X + all.Width * 0.75, all.Bottom), new(0, -all.Height / 2));
        Same(new(all.Center.X, all.Y, all.Width / 2, all.Height / 2));

        // A corner moves two edges, each as far as it's dragged.
        Drag(Now().Frame.BottomRight, new(-all.Width / 4, all.Height / 4));
        var tall = new Rect(all.Center.X, all.Y, all.Width / 4, all.Height * 0.75);
        Same(tall);

        // Moving keeps the size, and nothing reaches past the picture or turns inside out.
        Drag(tall.Center, new(900, 900));
        Same(new(new Point(all.Right - tall.Width, all.Bottom - tall.Height), tall.Size));
        Drag(Now().Frame.TopLeft, new(900, -900));
        Assert.Equal((24, all.Height), (Now().Frame.Width, Now().Frame.Height), (a, b) =>
            Math.Abs(a.Item1 - b.Item1) < 0.1 && Math.Abs(a.Item2 - b.Item2) < 0.1);
        Assert.Equal(all.Right, Now().Frame.Right, 1);
        model.CropPanel.ResetCommand.Execute(null);
        Same(all);

        // The same with the keyboard.
        box.Focus();
        window.KeyPress(Avalonia.Input.Key.Left, Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.ArrowLeft, null);
        Same(all.WithWidth(all.Width - 4));

        model.CropPanel.Place = new(0.75, 0.5, 0.25, 0.75);
        window.UpdateLayout();
        Capture(window, "4-crop-free");
        model.ClosePanelCommand.Execute(null);
        Assert.Contains("→ about", file.Status);
        model.Files[1].Crop = new(0.5, 0.25, 1, 0.5);
        await model.ConvertCommand.ExecuteAsync(null);
        using (var photo = new ImageMagick.MagickImage(file.OutputPath!))
        {
            Assert.Equal((300u, 450u), (photo.Width, photo.Height));
            using var pixels = photo.GetPixels();
            Assert.True(pixels.GetPixel(5, 5).ToColor()!.B > 200);
        }
        var video = FileSample.Take(model.Files[1].OutputPath!, TestContext.Current.CancellationToken)!;
        Assert.True(video.Matches(new(card.Destination with { Shape = PictureShape.Exactly(640, 180) })));

        // A typed ratio locks the frame to it.
        card.Shape = "Custom";
        (card.RatioWidthText, card.RatioHeightText) = ("3", "2");
        Assert.All(model.Files, f => Assert.True(f.ChoosesFix));
        model.OpenCropCommand.Execute(file);
        Assert.Equal((new CropPlace(), true), (model.CropPanel!.Place, model.CropPanel.HasOneSize));
        model.ClosePanelCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Aspect_ratio_and_resolution_can_be_chosen_for_photos_and_videos()
    {
        var clip = Path.Combine(_folder, "clip.mp4");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=640x360:d=2", "-pix_fmt", "yuv420p", clip], TestContext.Current.CancellationToken);
        var wide = Path.Combine(_folder, "wide.png");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 1600, 800))
            image.Write(wide);
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        await model.AddPathsAsync([clip, wide]);
        for (var i = 0; i < 200 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        var card = Get(model, DestinationKind.Everywhere);
        Assert.Equal(("Original", "Original"), (card.Shape, card.Resolution));
        Assert.All(model.Files, f => Assert.EndsWith("already works there", f.Status));

        card.Shape = "1:1";
        card.Resolution = "480p";
        Assert.Equal("JPG or MP4, for almost any device, 1:1, 480p", card.Description);
        Assert.All(model.Files, f => Assert.Equal((true, "Crop", "This has another aspect ratio."), (f.NeedsFix, f.FixName, f.FixNote)));
        model.Files[0].FixName = "Add Borders"; // One file's own choice.
        card.Border = "Black";
        Capture(window, "4-ratio");
        await model.ConvertCommand.ExecuteAsync(null);
        using (var photo = new ImageMagick.MagickImage(Path.Combine(_folder, "wide_resized.jpg")))
            Assert.Equal((480u, 480u), (photo.Width, photo.Height));
        var video = FileSample.Take(Path.Combine(_folder, "clip_resized.mp4"), TestContext.Current.CancellationToken)!;
        var square = new BatchOptions(card.Destination);
        Assert.True(video.Matches(square));

        // Every place keeps its own choices, and only this one was changed.
        Assert.Equal("Original", Get(model, DestinationKind.FormatResize).Shape);
        Assert.False(Get(model, DestinationKind.Email).AsksPicture);
        var social = Get(model, DestinationKind.Social);
        social.Site = "Instagram";
        Assert.Equal("Recommended", social.Shape);
        Assert.False(model.Files[0].NeedsFix); // The recommendation is for photos.
        Assert.Equal((true, "Leave As Is"), (model.Files[1].NeedsFix, model.Files[1].FixName));
        social.Shape = "Custom";
        Assert.Null(social.PickedShape); // Nothing is typed yet.
        social.RatioWidthText = "2.35";
        social.RatioHeightText = "x";
        Assert.True(social.RatioProblem);
        social.RatioHeightText = "1";
        Assert.Equal(PictureShape.Exactly(2.35, 1), social.PickedShape);
        social.Resolution = "Custom";
        social.HeightText = "700";
        social.Site = "X (formerly Twitter)";
        Assert.Equal(("Recommended", "", ""), (social.Shape, social.RatioWidthText, social.HeightText));

        model = new MainViewModel(AppSettings.Load(path)); // As if opened again.
        social = Get(model, DestinationKind.Social);
        social.Site = "Instagram";
        Assert.Equal(("2.35", "1", "700"), (social.RatioWidthText, social.RatioHeightText, social.HeightText));
        Assert.Equal(("1:1", "480p", "Crop"), (
            Get(model, DestinationKind.Everywhere).Shape, Get(model, DestinationKind.Everywhere).Resolution, Get(model, DestinationKind.Everywhere).Fix));
        social.Site = "Telegram";
        social.Choice = "Sticker";
        Assert.False(social.AsksPicture);
    }

    [AvaloniaFact]
    public async Task Sizes_follow_every_setting_that_changes_them()
    {
        // Both files already work, which used to make the quality do nothing.
        var clip = Path.Combine(_folder, "clip.mp4");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=1280x720:d=4", "-vf", "noise=alls=20:allf=t", "-pix_fmt", "yuv420p", "-crf", "12", clip],
            TestContext.Current.CancellationToken);
        var photo = Path.Combine(_folder, "photo.jpg");
        using (var image = new ImageMagick.MagickImage("plasma:", new ImageMagick.MagickReadSettings { Width = 1200, Height = 900 }) { Quality = 95 })
            image.Write(photo);
        var (_, model) = Open();
        var card = Get(model, DestinationKind.FormatResize);
        await model.AddPathsAsync([clip, photo]);
        async Task<string[]> Sizes()
        {
            for (var i = 0; i < 1200 && model.Files.Any(f => f.Sample is null || f.Status.EndsWith("calculating…")); i++)
                await Task.Delay(25, TestContext.Current.CancellationToken);
            return [.. model.Files.Select(f => f.Status)];
        }
        await Sizes();

        async Task Change(string what, Action change, bool video = true, bool photo = true)
        {
            var before = await Sizes();
            change();
            var after = await Sizes();
            Assert.True(video == (before[0] != after[0]), $"{what}, video: {before[0]}, then {after[0]}");
            Assert.True(photo == (before[1] != after[1]), $"{what}, photo: {before[1]}, then {after[1]}");
        }
        await Change("Low", () => card.Quality = "Low");
        Assert.Same(card, model.SelectedDestination); // Changing a card's settings picks it.
        await Change("Medium", () => card.Quality = "Medium");
        await Change("Resolution", () => card.Resolution = "480p");
        await Change("Shape", () => card.Shape = "1:1");
        await Change("Borders", () => card.Fix = "Add Borders");
        await Change("One file's borders", () => model.Files[1].FixName = "Leave As Is", video: false);
        await Change("Trim", () => model.Files[0].TrimEnd = "0:01", photo: false);
        await Change("Size limit", () => (card.SizeUnit, card.SizeText) = ("KB", "20"));
        await Change("No size limit", () => card.SizeText = "");
        await Change("Photo format", () => card.Format = "WebP", video: false);
        await Change("Video format", () => card.VideoKind = "GIF Without Sound", photo: false);
        await Change("Other card", () => Get(model, DestinationKind.Everywhere).Quality = "Low");

        model.Files[0].TrimEnd = "";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.All(model.Files, f => Assert.Equal(FileState.Done, f.State));
        Assert.True(new FileInfo(Path.Combine(_folder, "clip_compressed.mp4")).Length < new FileInfo(clip).Length / 2);
        Assert.True(new FileInfo(Path.Combine(_folder, "photo_compressed.jpg")).Length < new FileInfo(photo).Length / 2);
        Get(model, DestinationKind.Everywhere).Quality = "Medium";
        Assert.All(model.Files, f => Assert.Equal(FileState.Waiting, f.State)); // Finished files can be converted again.
    }

    [AvaloniaFact]
    public async Task Progress_moves_forward_and_cancel_keeps_finished_files()
    {
        var clip = Path.Combine(_folder, "clip.mkv");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=12", "-c:v", "libx264", "-preset", "ultrafast", clip],
            TestContext.Current.CancellationToken);
        var (window, model) = Open();
        model.SelectedDestination.Quality = "Highest";
        await model.AddPathsAsync([Sample("a.heic"), clip]);
        for (var i = 0; i < 400 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        // The wrapper alone would be copied in an instant, so ask for a new size.
        model.SelectedDestination = Get(model, DestinationKind.FormatResize);
        model.SelectedDestination.Resolution = "Custom";
        model.SelectedDestination.WidthText = "1600";

        var converting = model.ConvertCommand.ExecuteAsync(null);
        var video = model.Files[1];
        for (var i = 0; i < 400 && video.Progress < 5; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.InRange(video.Progress, 5, 99);
        Assert.InRange(model.Progress, 1, 99);
        Assert.True(video.IsWorking);
        Capture(window, "4-progress");
        model.CancelCommand.Execute(null);
        await converting;

        Assert.StartsWith("Cancelled.", model.Notice);
        Assert.Equal([FileState.Done, FileState.Waiting], model.Files.Select(f => f.State));
        Assert.Equal(["a.heic", "a_converted.jpg", "clip.mkv"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task Email_files_can_go_in_one_zip()
    {
        var path = Path.Combine(_folder, "settings.json");
        var (window, model) = Open(AppSettings.Load(path));
        var email = Get(model, DestinationKind.Email);
        Assert.False(email.Zip);
        email.Zip = true;
        Assert.Same(email, model.SelectedDestination); // Ticking the box picks the card too.
        Assert.True(Get(new MainViewModel(AppSettings.Load(path)), DestinationKind.Email).Zip);

        // Two files with the same name, one that already works and one that fails.
        var ready = Path.Combine(_folder, "ready.png");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 60, 60))
            image.Write(ready);
        var broken = Path.Combine(_folder, "broken.heic");
        File.WriteAllText(broken, "not a photo");
        await model.AddPathsAsync([Sample("example.heic"), Sample("other/example.heic"), ready, broken]);
        await model.ConvertCommand.ExecuteAsync(null);
        Capture(window, "4-zip");

        var zip = Path.Combine(_folder, "example_email and 2 more.zip");
        using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            Assert.Equal(["example_email (2).jpg", "example_email.jpg", "ready.png"], archive.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal([zip], Directory.GetFiles(_folder, "*_email*"));
        Assert.Equal(zip, model.Files[0].OutputPath);
        Assert.True(model.Files[3].IsFailed);
        Assert.StartsWith("3 files are ready in example_email and 2 more.zip, ", model.Notice);
        Assert.EndsWith("1 couldn't be converted.", model.Notice);

        model.ClearCommand.Execute(null);
        await model.AddPathsAsync([Sample("one.heic")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "one_email.zip")));
        Assert.StartsWith("1 file is ready in one_email.zip", model.Notice);
    }

    [AvaloniaFact]
    public async Task A_video_can_be_trimmed_and_become_an_mp3()
    {
        var clip = Path.Combine(_folder, "clip.mp4");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=320x240:d=8", "-f", "lavfi", "-i", "sine=d=8", "-pix_fmt", "yuv420p", clip],
            TestContext.Current.CancellationToken);
        var (window, model) = Open();
        await model.AddPathsAsync([clip, Sample("a.heic")]);
        for (var i = 0; i < 400 && model.Files.Any(f => f.Sample is null); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        var video = model.Files[0];
        Assert.Equal((true, false), (video.CanTrim, model.Files[1].CanTrim));
        Assert.EndsWith("already works there", video.Status);

        model.OpenTrimCommand.Execute(video);
        var panel = model.TrimPanel!;
        await panel.Loading;
        Assert.Equal((10, 960.0), (panel.Strip.Count, panel.Maximum * 120));
        Assert.NotNull(panel.Frame);
        Assert.EndsWith("already works there", video.Status); // Nothing is cut yet.
        Assert.Equal(("0:08", "Keeps 0:08 of 0:08"), (video.LengthText, panel.Selected));

        // Dragging the handles fills in the times.
        window.UpdateLayout();
        var bar = window.GetVisualDescendants().OfType<RangeBar>().Single();
        Point At(double seconds) => bar.TranslatePoint(
            new(RangeBar.HandleWidth + (bar.Bounds.Width - 2 * RangeBar.HandleWidth) * seconds / 8, 20), window)!.Value;
        window.MouseDown(At(0.1), Avalonia.Input.MouseButton.Left);
        window.MouseMove(At(2.5));
        window.MouseUp(At(2.5), Avalonia.Input.MouseButton.Left);
        window.MouseDown(At(8), Avalonia.Input.MouseButton.Left);
        window.MouseMove(At(6));
        window.MouseUp(At(6), Avalonia.Input.MouseButton.Left);
        Assert.Equal(("0:02.5", "0:06", "Keeps 0:03.5 of 0:08"), (video.TrimStart, video.TrimEnd, panel.Selected));
        await panel.Loading;
        Capture(window, "4-trim-drag");
        window.MouseDown(At(6), Avalonia.Input.MouseButton.Left);
        window.MouseMove(At(1)); // The handles can't cross.
        window.MouseUp(At(1), Avalonia.Input.MouseButton.Left);
        Assert.Equal("0:02.6", video.TrimEnd);

        // Typing moves the handles.
        video.TrimStart = "0:04";
        video.TrimEnd = "";
        Assert.Equal((4.0, 8.0), (bar.Start, bar.End));
        model.ClearTrimCommand.Execute(null);
        Assert.Equal((0.0, 8.0, false), (bar.Start, bar.End, video.IsTrimmed));
        video.TrimStart = "0:05";
        video.TrimEnd = "0:03";
        Assert.True(video.TrimProblem);
        Assert.False(model.ConvertCommand.CanExecute(null));
        Capture(window, "4-trim");
        video.TrimEnd = "0:07";
        Assert.False(video.TrimProblem);
        model.ClosePanelCommand.Execute(null);
        Assert.Null(model.TrimPanel);
        Assert.Equal("Keeps 0:05 to 0:07", video.TrimText);
        for (var i = 0; i < 400 && !video.Status.Contains("→ about"); i++)
        {
            Assert.EndsWith("calculating…", video.Status);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        Capture(window, "4-trimmed");

        var format = Get(model, DestinationKind.FormatResize);
        model.SelectedDestination = format;
        Assert.Equal(9, format.VideoKindNames.Count);
        Assert.Equal(2, Get(model, DestinationKind.Social).VideoKindNames.Count);
        format.VideoKind = "MP3 Sound Only";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.InRange(new FileInfo(Path.Combine(_folder, "clip_converted.mp3")).Length, 45_000, 55_000); // Two seconds.
    }

    [AvaloniaFact]
    public async Task A_file_can_be_compared_before_converting()
    {
        var (window, model) = Open();
        var broken = Path.Combine(_folder, "broken.heic");
        File.WriteAllText(broken, "not a photo");
        await model.AddPathsAsync([Sample("photo.heic"), broken]);

        model.OpenPreviewCommand.Execute(model.Files[0]);
        var panel = model.PreviewPanel!;
        Assert.True(panel.IsLoading);
        await panel.Loading;
        Assert.Equal((null, false), (panel.Problem, panel.IsLoading));
        Assert.Equal(panel.Before!.PixelSize, panel.After!.PixelSize);
        Assert.StartsWith("After, ", panel.AfterText);
        Assert.Equal(2, Directory.GetFiles(_folder).Length); // Nothing is saved.
        Capture(window, "4-preview");

        // Zoomed in, dragging one picture moves both.
        panel.IsCloseUp = true;
        window.UpdateLayout();
        var views = window.GetVisualDescendants().OfType<PictureView>().Where(v => v.IsEffectivelyVisible).ToArray();
        Assert.Equal(2, views.Length);
        var middle = views[1].TranslatePoint(new(80, 80), window)!.Value;
        window.MouseDown(middle, Avalonia.Input.MouseButton.Left);
        window.MouseMove(middle + new Point(-60, 0));
        window.MouseUp(middle + new Point(-60, 0), Avalonia.Input.MouseButton.Left);
        Assert.True(views[0].Center.X > 0.5);
        Assert.Equal(views[0].Center, views[1].Center);
        Capture(window, "4-preview-close");

        window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
        Assert.Null(model.PreviewPanel);

        model.OpenPreviewCommand.Execute(model.Files[1]);
        await model.PreviewPanel!.Loading;
        Assert.NotNull(model.PreviewPanel.Problem);
        await model.FinishAsync();
        Assert.Null(model.PreviewPanel);
    }

    [AvaloniaFact]
    public async Task A_slow_video_doesnt_hold_up_the_other_estimates()
    {
        var clip = Path.Combine(_folder, "clip.mkv");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=6", "-c:v", "libvpx", "-deadline", "realtime", "-cpu-used", "8", clip],
            TestContext.Current.CancellationToken);
        var (_, model) = Open();
        await model.AddPathsAsync([clip, Sample("photo.heic")]);
        for (var i = 0; i < 2000 && !model.Files[1].Status.Contains("→ about"); i++)
            await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Contains("→ about", model.Files[1].Status);
        Assert.EndsWith("→ calculating…", model.Files[0].Status);
        for (var i = 0; i < 1200 && !model.Files[0].Status.Contains("→ about"); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Contains("→ about", model.Files[0].Status);
    }

    [AvaloniaFact]
    public void Choices_are_remembered_or_reset()
    {
        var path = Path.Combine(_folder, "settings.json");
        MainViewModel Reopen() => new(AppSettings.Load(path), _ => true);
        var model = Reopen();
        model.SelectedDestination = Get(model, DestinationKind.Email);
        model.RemoveMetadata = true;
        model.RemoveDate = false;
        model.ReplaceOriginals = true;
        model.UsesShortNames = true;

        model = Reopen();
        Assert.Equal(DestinationKind.Email, model.SelectedDestination.Kind);
        Assert.Equal((true, true, false), (model.RemoveMetadata, model.RemoveLocation, model.RemoveDate));
        Assert.True(model.ReplaceOriginals);
        model.ResetsWhenClosed = true;
        model.UsesExplorerMenu = false;
        Assert.True(model.UsesShortNames); // Nothing changes until the app closes.

        model = Reopen();
        Assert.Equal(DestinationKind.Everywhere, model.SelectedDestination.Kind);
        Assert.Equal((false, true, false), (model.RemoveMetadata, model.UsesFullNames, model.UsesExplorerMenu));
        Assert.True(model.ResetsWhenClosed);
        Assert.False(model.ReplaceOriginals);
    }

    [AvaloniaFact]
    public async Task Closing_during_a_conversion_leaves_nothing_half_made()
    {
        var clip = Path.Combine(_folder, "clip.mkv");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=12", "-c:v", "libvpx", "-deadline", "realtime", "-cpu-used", "8", clip],
            TestContext.Current.CancellationToken);
        var (window, model) = Open();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        await model.AddPathsAsync([clip]);
        _ = model.ConvertCommand.ExecuteAsync(null);
        for (var i = 0; i < 400 && model.Files[0].Progress < 1; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(2, Directory.GetFiles(_folder).Length);

        window.Close();
        for (var i = 0; i < 200 && !closed; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(closed);
        Assert.Equal([clip], Directory.GetFiles(_folder));
    }

    [AvaloniaFact]
    public async Task The_format_card_lists_a_format_for_each_kind_of_file()
    {
        var (window, model) = Open();
        var card = Get(model, DestinationKind.FormatResize);
        string[] Lists()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            return [.. Boxes().Select(b => Avalonia.Automation.AutomationProperties.GetName(b)!)];
        }
        IEnumerable<ComboBox> Boxes() => window.GetVisualDescendants().OfType<ComboBox>()
            .Where(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b)?.EndsWith(" Format") == true);
        Assert.Equal(["Photos Format"], Lists()); // Where to pick one shows before there are any files.

        string Empty(string name)
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllText(path, "x");
            return path;
        }
        await model.AddPathsAsync([Empty("a.mp4"), Empty("b.mp3")]);
        Assert.Equal(["Videos Format", "Sound Format"], Lists());
        await model.AddPathsAsync([Empty("c.pdf"), Empty("d.csv"), Empty("e.md")]);
        Assert.Equal(["Photos Format", "Videos Format", "Sound Format", "Sheets Format", "Text Format"], Lists());
        Capture(window, "2-formats");

        // Picking a format on the card picks the card too.
        Assert.NotEqual(card, model.SelectedDestination);
        Boxes().First().SelectedItem = "PNG";
        Assert.Equal((card, PhotoFormat.Png), (model.SelectedDestination, card.PickedFormat));
        model.ClearCommand.Execute(null);
        Assert.Equal(["Photos Format"], Lists());
    }

    [AvaloniaFact]
    public async Task Files_that_cant_go_there_say_so_before_converting()
    {
        var (window, model) = Open();
        var song = Path.Combine(_folder, "song.mp3");
        File.WriteAllText(song, "x");
        await model.AddPathsAsync([Sample("a.heic"), song]);
        var social = Get(model, DestinationKind.Social);
        model.SelectedDestination = social;
        social.Site = "Instagram";
        Assert.Equal([false, true], model.Files.Select(f => f.HasProblem));
        Assert.Equal("Instagram doesn't take sound files, only photos and videos.", model.Files[1].Status);
        Capture(window, "2-problem");
        social.Site = "Discord";
        Assert.All(model.Files, f => Assert.False(f.HasProblem));
        Assert.DoesNotContain("Instagram", model.Files[1].Status);

        // Someone without Word sees the button for LibreOffice right away.
        var file = model.Files[0];
        file.Expect(null, false, "This needs Microsoft Word", "https://example.com");
        Assert.Equal((true, false, "https://example.com"), (file.HasProblem, file.IsFailed, file.Link));
        file.Reset();
        Assert.Equal((false, null), (file.HasProblem, file.Link));
    }

    [AvaloniaFact]
    public async Task The_message_says_which_files_have_no_new_one()
    {
        string Jpg(string name)
        {
            var path = Path.Combine(_folder, name);
            using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Teal, 600, 400);
            image.Write(path);
            return path;
        }
        var (_, model) = Open();
        await model.AddPathsAsync([Jpg("a.jpg")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal("This file already works, so use the original.", model.Notice);

        await model.AddPathsAsync([Sample("b.heic")]);
        model.SelectedDestination.Quality = "Highest"; // Everything starts over.
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal("1 file converted. 1 already works, so use the original.", model.Notice);

        model.RemoveCommand.Execute(model.Files[1]);
        await model.AddPathsAsync([Jpg("c.jpg")]);
        model.SelectedDestination.Quality = "High";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal("These 2 files already work, so use the originals.", model.Notice);
    }

    [AvaloniaFact]
    public void The_window_fits_on_a_small_screen()
    {
        var window = new MainWindow();
        window.FitIn(new(1280, 672)); // A full HD laptop at 150%, without the taskbar.
        Assert.Equal((960, 632), (window.Width, window.Height));
        window.FitIn(new(1093, 566)); // 1366 x 768 at 125%.
        Assert.Equal((526, 526), (window.MinHeight, window.Height));
        window = new MainWindow();
        window.FitIn(new(2560, 1392));
        Assert.Equal((960, 700, 600), (window.Width, window.Height, window.MinHeight));
    }

    [AvaloniaFact]
    public void Metadata_choices_stay_sensible()
    {
        var (window, model) = Open();
        Assert.False(model.RemoveMetadata);
        Assert.Equal("Hidden details, such as where a photo was taken.", model.MetadataSummary);
        model.RemoveMetadata = true;
        Assert.Contains("every hidden detail", model.MetadataSummary);

        model.ToggleMetadataOptionsCommand.Execute(null);
        model.RemoveDate = model.RemoveCamera = false;
        Assert.Equal("Removes location, names and notes, plus editing data that can repeat them.", model.MetadataSummary);
        Capture(window, "7-metadata");

        // Choosing nothing is the same as switching it off, and switching it on starts fresh.
        model.RemoveLocation = model.RemoveNames = false;
        Assert.False(model.RemoveMetadata);
        model.RemoveMetadata = true;
        Assert.True(model.RemoveLocation && model.RemoveDate && model.RemoveCamera && model.RemoveNames);
    }

    [AvaloniaFact]
    public async Task Replacing_the_original_is_a_choice_and_the_list_follows_the_new_file()
    {
        var (window, model) = Open();
        window.UpdateLayout();
        Assert.False(model.RemoveMetadata); // Replacing doesn't depend on it.
        Assert.True(window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content is "Replace the Original") is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true });
        Assert.False(model.ReplaceOriginals);
        Assert.Null(model.ReplaceNote);
        Assert.Contains("never change", model.SaveNote);
        model.ReplaceOriginals = true;
        Assert.Contains("Recycle Bin", model.SaveNote);
        Assert.DoesNotContain("lower quality", model.ReplaceNote);
        model.SelectedDestination.Quality = "Low";
        Assert.Contains("lower quality", model.ReplaceNote);
        model.SelectedDestination.Quality = "High";
        Assert.DoesNotContain("lower quality", model.ReplaceNote);

        model.SelectedDestination = Get(model, DestinationKind.Email);
        model.SelectedDestination.Zip = true;
        Assert.False(model.CanReplace);
        Assert.Contains("stay where they are", model.ReplaceNote);
        model.SelectedDestination.Zip = false;
        Assert.True(model.CanReplace);

        model.SelectedDestination = Get(model, DestinationKind.Social);
        Assert.Contains("lower quality", model.ReplaceNote);
        var clip = Path.Combine(_folder, "beach.mov");
        VideoTool.Run(["-f", "lavfi", "-i", "testsrc2=s=320x240:r=30:d=4", "-pix_fmt", "yuv420p", clip], TestContext.Current.CancellationToken);
        await model.AddPathsAsync([clip, Sample("photo.heic")]);
        for (var i = 0; i < 400 && !model.Files.All(f => f.WasSampled); i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        model.Files[0].TrimEnd = "0:02";
        Capture(window, "7-replace");
        await model.ConvertCommand.ExecuteAsync(null);

        Assert.Equal(["beach.mp4", "photo.jpg"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
        Assert.Equal(["beach.mp4", "photo.jpg"], model.Files.Select(f => f.Name));
        Assert.All(model.Files, f => Assert.Equal((FileState.Done, f.Path, true), (f.State, f.OutputPath, f.Status.Contains("replaced the original"))));
        Capture(window, "7-replaced");

        // Cutting the new file again would take off more.
        Assert.False(model.Files[0].IsTrimmed);
        for (var i = 0; i < 400 && model.Files[0].Sample is null; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.InRange(model.Files[0].Sample!.Duration!.Value.TotalSeconds, 1.9, 2.2);
    }

    [AvaloniaFact]
    public async Task A_typed_name_and_replacing_work_together()
    {
        var (_, model) = Open(new AppSettings { RemoveMetadata = true, ReplaceOriginals = true });
        await model.AddPathsAsync([Sample("photo.heic")]);
        var file = model.Files[0];
        model.RenameCommand.Execute(file);
        file.TypedName = "Beach";
        await model.ConvertCommand.ExecuteAsync(null);

        Assert.Equal(["Beach.jpg"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        Assert.Equal(("Beach.jpg", "Beach.jpg", false, FileState.Done), (file.Name, file.ShownName, file.IsRenamed, file.State));
        Assert.Contains("replaced the original", file.Status);
        await model.FinishAsync();
    }

    [AvaloniaFact]
    public async Task Test_viewer_shows_heic_and_notices_new_photos()
    {
        var viewer = new PhotoViewer.ViewerWindow(Path.GetDirectoryName(Sample("viewer/first.heic"))!);
        viewer.Show();
        for (var i = 0; i < 100 && !viewer.Details.Contains("Metadata"); i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Capture(viewer, "8-viewer");
        Assert.Contains("480 × 640", viewer.Details);
        Assert.Contains("Metadata: location, date taken, camera details.", viewer.Details);

        Sample("viewer/second.heic");
        viewer.RefreshList();
        Assert.Equal(2, viewer.GetVisualDescendants().OfType<ListBox>().Single().ItemCount);
        Assert.StartsWith("first.heic", viewer.Title);
        viewer.Close();
    }

    [AvaloniaFact]
    public async Task Changing_the_destination_makes_finished_photos_ready_again()
    {
        var (_, model) = Open();
        await model.AddPathsAsync([Sample("a.heic")]);
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.Equal(FileState.Done, model.Files[0].State);
        Assert.False(model.ConvertCommand.CanExecute(null)); // No accidental second copies.

        model.SelectedDestination = Get(model, DestinationKind.FormatResize);
        Assert.Equal(FileState.Waiting, model.Files[0].State);
        model.SelectedDestination.Format = "PNG";
        await model.ConvertCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(_folder, "a_converted.png")));
    }

    [AvaloniaFact]
    public void Every_destination_and_the_about_screen_can_be_shown_in_both_themes()
    {
        var (window, model) = Open();
        foreach (var kind in Kinds)
        {
            model.SelectedDestination = Get(model, kind);
            Assert.NotNull(window.CaptureRenderedFrame());
        }

        window.RequestedThemeVariant = ThemeVariant.Dark;
        Capture(window, "5-dark");
        model.OpenSettingsCommand.Execute(null);
        Capture(window, "9-settings-dark");
        model.ShowAboutCommand.Execute(null);
        window.RequestedThemeVariant = ThemeVariant.Light;
        Capture(window, "6-about");
    }

    [Theory]
    [InlineData("5", 5.0)]
    [InlineData("1:30", 90.0)]
    [InlineData("1:02:03,5", 3723.5)]
    [InlineData("1:75", null)]
    [InlineData("-1", null)]
    [InlineData("", null)]
    public void Typed_times_are_understood(string text, double? seconds) =>
        Assert.Equal(seconds, Sizes.ParseTime(text)?.TotalSeconds);

    [Theory]
    [InlineData("2", "MB", 2_000_000L)]
    [InlineData("1,5", "MB", 1_500_000L)]
    [InlineData(" 1.5 ", "MB", 1_500_000L)]
    [InlineData("200", "KB", 200_000L)]
    [InlineData("0", "MB", null)]
    [InlineData("-1", "MB", null)]
    [InlineData("", "MB", null)]
    [InlineData("5000", "MB", null)]
    public void Typed_sizes_are_understood(string text, string unit, long? expected) =>
        Assert.Equal(expected, Sizes.Parse(text, unit));
}
