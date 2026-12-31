using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WorksThere.App.Theme;
using WorksThere.App.ViewModels;
using WorksThere.Core;

namespace WorksThere.App;

/// <summary>
/// Uses every feature of the app in order, the way a person would, and writes down what worked. The test download
/// starts it with "--test-everything (samples) (results)". It works on copies in a temporary folder,
/// with settings of its own, and leaves nothing behind.
/// </summary>
/// <param name="samples">The folder with one file in every format.</param>
/// <param name="work">Where the copies and the settings go.</param>
/// <param name="results">Gets one line per check in results.jsonl, and pictures.</param>
public sealed class FeatureTest(Window window, MainViewModel model, string samples, string results, string work)
{
    public const string Argument = "--test-everything";

    internal sealed record Row(string Group, string Name, string Result, string Note, double Seconds, string? Picture);

    private sealed class Problem(string message) : Exception(message);

    private sealed class NotTested(string message) : Exception(message);

    private string _group = "";
    private int _step;
    private Action? _undo; // Puts back the choices of a check, also when it fails.

    public int Failures { get; private set; }

    /// <summary>The folder of settings and files for one run, so the person's own are never touched.</summary>
    public static string CreateWorkFolder() => Directory.CreateTempSubdirectory("WorksThere-test-").FullName;

    public async Task RunAsync()
    {
        Directory.CreateDirectory(results);
        await Files();
        await Everywhere();
        await Social();
        await Email();
        await FormatResize();
        await Panels();
        await Metadata();
        await Problems();
        await Settings();
        await Appearance();
        await Windows();
        await Updates();
        window.Title = "WorksThere";
    }

    private async Task Files()
    {
        _group = "The File List";
        await Check("Every sample can be added", async () =>
        {
            await AddAsync([.. Directory.GetDirectories(samples).SelectMany(Directory.GetFiles)]);
            var formats = model.Files.Select(f => Path.GetExtension(f.Path).ToLowerInvariant()).ToHashSet();
            var missing = FileKinds.Extensions.Except(formats).ToList();
            Expect(missing.Count == 0, $"No sample for {string.Join(", ", missing)}.");
            return $"{model.Files.Count} files in {formats.Count} formats";
        });
        await Check("Sizes are estimated before converting", async () =>
        {
            await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Videos", "MP4 video.mp4"));
            Pick(DestinationKind.FormatResize);
            await Until(() => model.Files.All(f => f.Status.Contains("about") || f.Status.Contains("already")), 60, "The list never showed the new sizes.");
            return string.Join(". ", model.Files.Select(f => f.Status));
        });
        await Check("Files the app doesn't open are skipped", async () =>
        {
            var other = Path.Combine(work, "notes.ini");
            File.WriteAllText(other, "text");
            await AddAsync(other);
            Expect(model.Files.Count == 0 && model.Notice is not null, "It wasn't skipped.");
            return model.Notice!;
        });
        await Check("A name can be typed for the new file", async () =>
        {
            Pick(DestinationKind.Social).Site = "Discord";
            await AddAsync(Sample("Photos", "HEIC photo.heic"));
            var file = model.Files[0];
            model.RenameCommand.Execute(file);
            file.TypedName = "My holiday: day 1";
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(Path.GetFileName(file.OutputPath) == "My holiday day 1.jpg", $"It's called {Path.GetFileName(file.OutputPath)}.");
            Expect(File.Exists(file.Path), "The original is gone.");
            return "My holiday day 1.jpg";
        });
        await Check("One file can get its own folder", async () =>
        {
            _undo = () => model.ChoosesFolders = false;
            model.ChoosesFolders = true;
            Pick(DestinationKind.Everywhere);
            await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Photos", "HEIF photo.heif"));
            var folder = Directory.CreateDirectory(Path.Combine(work, "My Own Folder")).FullName;
            model.ChooseFolder(model.Files[0], folder);
            Picture("own-folder");
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(Path.GetDirectoryName(model.Files[0].OutputPath) == folder, "It was saved somewhere else.");
            Expect(Path.GetDirectoryName(model.Files[1].OutputPath) == Path.GetDirectoryName(model.Files[1].Path), "The other file moved too.");
            return Outcome();
        });
        await Check("Copied files can be pasted into the list", async () =>
        {
            model.ClearCommand.Execute(null);
            string[] files = [CopyOf(Sample("Photos", "HEIC photo.heic")), CopyOf(Sample("Videos", "MP4 video.mp4"))];
            if (HasRealClipboard)
                RunPowerShell("Set-Clipboard -LiteralPath " + string.Join(", ", files.Select(f => $"'{f.Replace("'", "''")}'")));
            else
                await window.Clipboard!.SetFilesAsync([.. (await Task.WhenAll(files.Select(f => window.StorageProvider.TryGetFileFromPathAsync(f)))).OfType<IStorageItem>()]);
            PressPaste();
            await Until(() => model.Files.Count == 2, 20, $"{model.Files.Count} files came. {model.Notice}");
            return string.Join(" and ", model.Files.Select(f => f.Name));
        });
        await Check("A screenshot can be pasted, converted and copied", async () =>
        {
            Pick(DestinationKind.Social).Site = "Discord";
            model.ClearCommand.Execute(null);
            // Through Windows, the way Print Screen does it.
            if (!HasRealClipboard)
                await window.Clipboard!.SetBitmapAsync(new RenderTargetBitmap(new(320, 200)));
            else
                RunPowerShell("Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $picture = New-Object Drawing.Bitmap 320, 200; "
                    + "$paint = [Drawing.Graphics]::FromImage($picture); $paint.Clear([Drawing.Color]::Tomato); [Windows.Forms.Clipboard]::SetImage($picture)");
            PressPaste();
            await Until(() => model.Files.Count == 1, 20, $"It didn't come. {model.Notice}");
            Picture("pasted-screenshot");
            await model.ConvertCommand.ExecuteAsync(null);
            var file = model.Files[0];
            Expect(file.State == FileState.Done && Path.GetDirectoryName(file.OutputPath) == model.PicturesFolder, $"{file.Status} {file.OutputPath}");
            var facts = FileFacts.Read(file.OutputPath!);
            Expect((facts.Width, facts.Height) == (320u, 200u), $"It's {facts.Width} × {facts.Height}.");
            await ((Views.MainWindow)window).CopyAsync(file);
            Expect(file.IsCopied, model.Notice ?? "It wasn't copied.");
            var copied = HasRealClipboard ? RunPowerShell("(Get-Clipboard -Format FileDropList).FullName")
                : (await window.Clipboard!.TryGetFileAsync())?.TryGetLocalPath();
            Expect(copied == file.OutputPath, $"Windows sees “{copied}” instead of {file.OutputPath}.");
            return Outcome();
        });
        await Check("Files can be removed, and the list cleared", async () =>
        {
            await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Photos", "JPG photo.jpg"));
            model.RemoveCommand.Execute(model.Files[0]);
            Expect(model.Files.Count == 1, "Removing one didn't work.");
            model.ClearCommand.Execute(null);
            Expect(model.Files.Count == 0, "Clearing didn't work.");
            return "";
        });
    }

    private async Task Everywhere()
    {
        _group = "Works Everywhere";
        foreach (var (folder, endings) in new[]
        {
            ("Photos", new[] { ".jpg", ".jpeg", ".jfif", ".png" }), ("Videos", [".mp4", ".gif"]), ("Sound", [".mp3", ".m4a"]),
            ("Spreadsheets", []), ("Text and Ebooks", [".html", ".htm", ".txt", ".jpg"]), ("Documents", [".pdf"]),
        })
        {
            await Check(folder, async () =>
            {
                Pick(DestinationKind.Everywhere);
                var files = Directory.GetFiles(Path.Combine(samples, folder));
                var hasOffice = await Task.Run(FileFacts.CanReadOfficeFiles);
                if (folder == "Documents" && !hasOffice)
                    files = [.. files.Where(f => FileKinds.Of(f) == FileKind.Pdf)];
                await ConvertAsync(files);
                foreach (var file in endings.Length == 0 ? [] : model.Files.ToList())
                    Expect(endings.Contains(Ending(file)), $"{file.Name} became {Ending(file)}.");
                return $"{files.Length} files{(folder == "Documents" && !hasOffice ? ", only PDFs. Word and PowerPoint files need LibreOffice" : "")}";
            });
        }
        await Check("Word and PowerPoint files", async () =>
        {
            Pick(DestinationKind.Everywhere);
            var hasOffice = await Task.Run(FileFacts.CanReadOfficeFiles);
            await AddAsync(Sample("Documents", "Word letter.docx"), Sample("Documents", "PowerPoint slides.pptx"));
            if (!hasOffice)
                await Until(() => model.Files.All(f => f.HasProblem && f.Link is not null), 60, "The list should say what they need before converting.");
            await model.ConvertCommand.ExecuteAsync(null);
            if (hasOffice)
            {
                await Verify();
                return "They became PDFs";
            }
            Expect(model.Files.All(f => f.IsFailed && f.Link is not null), "The app should explain that LibreOffice is needed.");
            throw new NotTested("LibreOffice isn't installed here. The app explained that and offered it, which is right");
        });
    }

    private async Task Social()
    {
        _group = "Ready for Social Media";
        foreach (var site in SocialSite.All)
        {
            await Check(site.Name, async () =>
            {
                var card = Pick(DestinationKind.Social);
                card.Site = site.Name;
                await ConvertAsync(Sample("Photos", "HEIC photo.heic"), Sample("Photos", "PNG photo.png"), Sample("Photos", "TIFF photo.tiff"),
                    Sample("Videos", "MOV phone video, H.265.mov"), Sample("Documents", "PDF letter.pdf"));
                CheckLimit(card);
                return card.Description;
            });
            foreach (var choice in site.Choices.Skip(1).Where(c => !c.IsSticker))
            {
                await Check($"{site.Name}, {choice.Name}", async () =>
                {
                    var card = Pick(DestinationKind.Social);
                    (card.Site, card.Choice) = (site.Name, choice.Name);
                    _undo = () => card.Choice = site.Choices[0].Name;
                    await ConvertAsync(Sample("Photos", "HEIC photo.heic"), Sample("Videos", "WMV video.wmv"));
                    CheckLimit(card);
                    return card.Description;
                });
            }
        }
        await Check("Discord, each photo format", async () =>
        {
            var card = Pick(DestinationKind.Social);
            card.Site = "Discord";
            _undo = () => card.Format = "Automatic";
            foreach (var (format, ending) in new[] { ("JPG", ".jpg"), ("PNG", ".png"), ("WebP", ".webp") })
            {
                card.Format = format;
                await ConvertAsync(Sample("Photos", "HEIC photo.heic"));
                Expect(Ending(model.Files[0]) == ending, $"{format} became {Ending(model.Files[0])}.");
            }
            return "JPG, PNG and WebP";
        });
        await Check("Discord, a video as a GIF", async () =>
        {
            var card = Pick(DestinationKind.Social);
            (card.Site, card.VideoKind) = ("Discord", "GIF Without Sound");
            _undo = () => card.VideoKind = "MP4 Video";
            await ConvertAsync(Sample("Videos", "MP4 video.mp4"));
            Expect(Ending(model.Files[0]) == ".gif", "It isn't a GIF.");
            CheckLimit(card);
            return model.Files[0].Status;
        });
        await Check("Telegram, stickers", async () =>
        {
            var card = Pick(DestinationKind.Social);
            (card.Site, card.Choice) = ("Telegram", "Sticker");
            _undo = () => card.Choice = "Photo or Video";
            var facts = await ConvertAsync(Sample("Photos", "See-through picture.png"), Sample("Videos", "MP4 video.mp4"));
            Expect(facts.All(f => Math.Max(f.Width, f.Height) == 512), "A sticker must be 512 pixels.");
            return "A photo and a video sticker, 512 pixels";
        });
        foreach (var fix in new[] { "Crop", "Add Borders" })
        {
            await Check($"Instagram, a tall photo with {fix}", async () =>
            {
                Pick(DestinationKind.Social).Site = "Instagram";
                await AddAsync(Sample("Photos", "Tall photo to crop.jpg"));
                await Until(() => model.Files[0].NeedsFix, 20, "The list didn't offer to crop it.");
                model.Files[0].FixName = fix;
                model.ClosePanelCommand.Execute(null);
                await model.ConvertCommand.ExecuteAsync(null);
                var facts = (await Verify())[0];
                Expect(Math.Abs((double)facts.Width / facts.Height - 0.75) < 0.01, $"It's {facts.Width} × {facts.Height}, not 3:4.");
                return $"{facts.Width} × {facts.Height}";
            });
        }
    }

    private async Task Email()
    {
        _group = "Ready for Email";
        await Check("All files stay under the limit together", async () =>
        {
            var card = Pick(DestinationKind.Email);
            (card.SizeUnit, card.SizeText) = ("MB", "1");
            _undo = () => card.SizeText = "14";
            await ConvertAsync(Sample("Photos", "BMP photo.bmp"), Sample("Photos", "HEIC photo.heic"), Sample("Videos", "MPG video.mpg"));
            var total = model.Files.Sum(f => new FileInfo(f.OutputPath ?? f.Path).Length);
            Expect(total <= 1_000_000, $"They're {Sizes.Describe(total)} together.");
            return $"{Sizes.Describe(total)} of 1 MB";
        });
        await Check("Photos and videos keep their format, or become JPG and MP4", async () =>
        {
            var card = Pick(DestinationKind.Email);
            _undo = () => (card.Format, card.VideoKind) = ("Automatic", "MP4 Video");
            foreach (var (photos, videos, endings) in new[] { ("Original", "Original", new[] { ".heic", ".png", ".mov" }), ("JPG", "MP4 Video", [".jpg", ".jpg", ".mp4"]) })
            {
                (card.Format, card.VideoKind) = (photos, videos);
                await ConvertAsync(Sample("Photos", "HEIC photo.heic"), Sample("Photos", "PNG photo.png"), Sample("Videos", "MOV phone video, H.265.mov"));
                var made = model.Files.Select(Ending).ToArray();
                Expect(made.SequenceEqual(endings), $"With {photos} they became {string.Join(", ", made)}.");
            }
            return "";
        });
        await Check("Zip Files", async () =>
        {
            var card = Pick(DestinationKind.Email);
            card.Zip = true;
            _undo = () => card.Zip = false;
            await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Documents", "PDF letter.pdf"), Sample("Spreadsheets", "Excel orders.xlsx"));
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(model.Files.All(f => !f.IsFailed), model.Notice ?? "");
            var zip = model.Files[0].OutputPath!;
            Expect(FileFacts.Read(zip).Parts == 3, "The zip doesn't have 3 files.");
            return model.Notice!;
        });
    }

    private async Task FormatResize()
    {
        _group = "Format/Resize";
        foreach (var (format, ending) in new[] { ("JPG", ".jpg"), ("PNG", ".png"), ("WebP", ".webp"), ("AVIF", ".avif"), ("TIFF", ".tiff"), ("BMP", ".bmp"), ("PDF", ".pdf") })
        {
            await Check($"Photos to {format}", async () =>
            {
                Pick(DestinationKind.FormatResize).Format = format;
                var source = format == "JPG" ? "PNG photo.png" : "JPG photo.jpg";
                await ConvertAsync(Sample("Photos", source), Sample("Photos", "HEIC photo.heic"));
                Expect(model.Files.All(f => Ending(f)[..3] == ending[..3]), $"It became {Ending(model.Files[0])}.");
                return Outcome();
            });
        }
        await Check("PDF pages to pictures", async () =>
        {
            Pick(DestinationKind.FormatResize).Format = "PNG";
            await AddAsync(Sample("Documents", "PDF slides.pdf"));
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(!model.Files[0].IsFailed, model.Files[0].Status);
            return Outcome();
        });
        await Check("Combine into One PDF, on Letter paper", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            (card.Combine, card.Paper) = (true, "Letter");
            _undo = () => (card.Paper, card.Combine, card.Format) = ("Fit Photo", false, "JPG");
            await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Documents", "PDF slides.pdf"), Sample("Photos", "JPG photo.jpg"));
            await Until(() => model.Files.All(f => f.CanMove), 20, "The order can't be changed.");
            model.MoveDownCommand.Execute(model.Files[0]);
            var pages = FileFacts.Read(model.Files.Single(f => f.IsPdf).Path).Parts + 2;
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(!model.Files[0].IsFailed, model.Notice ?? "");
            Expect(FileFacts.Read(model.Files[0].OutputPath!).Parts == pages, $"It should have {pages} pages.");
            return model.Notice!;
        });
        foreach (var kind in Pick(DestinationKind.FormatResize).VideoKindNames)
        {
            var ending = "." + kind.Split(' ')[0].ToLowerInvariant();
            foreach (var encoding in EncodingsOf(kind))
            {
                await Check($"Videos to {kind}{(encoding is null ? "" : $", {encoding}")}", async () =>
                {
                    var card = Pick(DestinationKind.FormatResize);
                    card.VideoKind = kind;
                    if (encoding is not null)
                        card.Encoding = encoding;
                    var facts = (await ConvertAsync(Sample("Videos", "AVI video.avi")))[0];
                    Expect(Ending(model.Files[0]) == ending, $"It became {Ending(model.Files[0])}.");
                    var codec = encoding switch { "H.264" => "h264", "H.265" => "hevc", "VP9" => "vp9", "AV1" => "av1", _ => null };
                    Expect(codec is null || facts.VideoCodec == codec, $"It has {facts.VideoCodec}.");
                    return Outcome();
                });
            }
        }
        var resize = Pick(DestinationKind.FormatResize);
        (resize.VideoKind, resize.Encoding) = ("MP4 Video", "H.264");

        foreach (var kind in resize.SoundKindNames)
        {
            await Check($"Sound to {kind}", async () =>
            {
                Pick(DestinationKind.FormatResize).SoundKind = kind;
                await ConvertAsync(Sample("Sound", "OGG sound.ogg"));
                Expect(model.Files[0].OutputPath!.Contains("_converted."), "The name doesn't say so.");
                Expect(Ending(model.Files[0]) == "." + kind.ToLowerInvariant(), $"It became {Ending(model.Files[0])}.");
                return Outcome();
            });
        }
        foreach (var (kind, source, ending) in new[] { ("CSV", "Excel orders.xlsx", ".csv"), ("Excel", "CSV orders.csv", ".xlsx") })
        {
            await Check($"Spreadsheets to {kind}", async () =>
            {
                Pick(DestinationKind.FormatResize).SheetKind = kind;
                var facts = await ConvertAsync(Sample("Spreadsheets", source));
                Expect(Path.GetExtension(FirstFile(model.Files[0])) == ending, $"It became {Path.GetFileName(FirstFile(model.Files[0]))}.");
                Expect(facts[0].Parts > 0, "The rows aren't there.");
                return Outcome();
            });
        }
        foreach (var (kind, source, ending) in new[]
            { ("HTML", "Ebook.epub", ".html"), ("Markdown", "Web page.html", ".md"), ("EPUB", "Markdown notes.md", ".epub"), ("Plain Text", "Ebook.epub", ".txt") })
        {
            await Check($"Text and ebooks to {kind}", async () =>
            {
                Pick(DestinationKind.FormatResize).TextKind = kind;
                await ConvertAsync(Sample("Text and Ebooks", source));
                Expect(Ending(model.Files[0]) == ending, $"It became {Ending(model.Files[0])}.");
                return Outcome();
            });
        }
        await Check("Higher quality makes larger files", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            card.Format = "JPG";
            _undo = () => card.Quality = "High";
            List<long> sizes = [];
            foreach (var quality in card.QualityNames)
            {
                card.Quality = quality;
                await ConvertAsync(Sample("Photos", "BMP photo.bmp"));
                sizes.Add(new FileInfo(model.Files[0].OutputPath!).Length);
            }
            Expect(sizes.SequenceEqual(sizes.Order()) && sizes[0] < sizes[^1], "The sizes don't go up.");
            return string.Join(", ", card.QualityNames.Zip(sizes, (q, s) => $"{q} {Sizes.Describe(s)}"));
        });
        await Check("A size limit", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            (card.SizeUnit, card.SizeText) = ("KB", "100");
            _undo = () => card.SizeText = "";
            await ConvertAsync(Sample("Photos", "BMP photo.bmp"), Sample("Videos", "MPG video.mpg"));
            CheckLimit(card);
            return Outcome();
        });
        await Check("Aspect ratio and resolution", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            (card.Shape, card.Resolution) = ("1:1", "480p");
            _undo = () => (card.Shape, card.Resolution) = ("Original", "Original");
            var facts = await ConvertAsync(Sample("Photos", "HEIC photo.heic"), Sample("Videos", "MP4 video.mp4"));
            Expect(facts.All(f => f.Width == f.Height && f.Width <= 480), string.Join(", ", facts.Select(f => $"{f.Width} × {f.Height}")));
            return string.Join(" and ", facts.Select(f => $"{f.Width} × {f.Height}"));
        });
        await Check("Frame rate and bitrate", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            (card.FrameRate, card.MegabitsText) = ("15", "0.5");
            _undo = () => (card.FrameRate, card.MegabitsText) = ("Original", "");
            var facts = (await ConvertAsync(Sample("Videos", "AVI video.avi")))[0];
            Expect(Math.Abs(facts.FramesPerSecond - 15) < 0.5, $"It has {facts.FramesPerSecond} frames per second.");
            return Outcome();
        });
    }

    private async Task Panels()
    {
        _group = "Trim, Crop and Preview";
        foreach (var (folder, name) in new[] { ("Videos", "MP4 video.mp4"), ("Sound", "MP3 song.mp3") })
        {
            await Check($"Trim, {name}", async () =>
            {
                Pick(DestinationKind.FormatResize);
                await AddAsync(Sample(folder, name));
                await Until(() => model.Files[0].CanTrim, 20, "Trim wasn't offered.");
                model.OpenTrimCommand.Execute(model.Files[0]);
                Expect(model.TrimPanel is not null, "The panel didn't open.");
                await model.TrimPanel!.Loading;
                (model.TrimPanel.Start, model.TrimPanel.End) = (0.5, 1.5);
                Picture($"trim-{folder}");
                model.ClosePanelCommand.Execute(null);
                await model.ConvertCommand.ExecuteAsync(null);
                var facts = (await Verify())[0];
                Expect(facts.Seconds is > 0.8 and < 1.4, $"It's {facts.Seconds:0.0} seconds long.");
                return $"{facts.Seconds:0.0} seconds";
            });
        }
        foreach (var (folder, name) in new[] { ("Photos", "JPG photo.jpg"), ("Videos", "MP4 video.mp4") })
        {
            await Check($"Rotate, {name}", async () =>
            {
                Pick(DestinationKind.Everywhere);
                await AddAsync(Sample(folder, name));
                await Until(() => model.Files[0].CanTurn, 20, "Rotate wasn't offered.");
                model.OpenTurnCommand.Execute(model.Files[0]);
                await model.TurnPanel!.Loading;
                Expect(model.TurnPanel is { Failed: false, Picture: not null }, "The picture didn't appear.");
                model.TurnPanel.RightCommand.Execute(null);
                Picture($"rotate-{folder}");
                model.ClosePanelCommand.Execute(null);
                await model.ConvertCommand.ExecuteAsync(null);
                var facts = (await Verify())[0];
                var before = FileFacts.Read(Sample(folder, name));
                Expect((facts.Width, facts.Height) == (before.Height, before.Width), $"It's {facts.Width} × {facts.Height}.");
                Expect(model.Files[0].OutputPath!.Contains("_rotated."), "The name doesn't say so.");
                return $"{before.Width} × {before.Height} became {facts.Width} × {facts.Height}";
            });
        }
        await Check("Remove Sound", async () =>
        {
            Pick(DestinationKind.Everywhere);
            await AddAsync(Sample("Videos", "MP4 video.mp4"), Sample("Videos", "WMV video.wmv"), Sample("Videos", "MOV phone video, H.265.mov"));
            await Until(() => model.Files.All(f => f.CanRemoveSound), 20, "It wasn't offered.");
            model.Files[0].RemovesSound = model.Files[1].RemovesSound = true;
            Picture("remove-sound");
            await model.ConvertCommand.ExecuteAsync(null);
            var facts = await Verify();
            Expect(facts.Take(2).All(f => f.AudioCodec is null), "There is still sound.");
            Expect(facts[2].AudioCodec is not null, "The other video lost its sound too.");
            Expect(model.Files.Take(2).All(f => f.OutputPath!.Contains("_nosound.")), "The names don't say so.");
            return Outcome();
        });
        await Check("Crop, with a frame placed by hand", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            card.Shape = "1:1";
            _undo = () => card.Shape = "Original";
            await AddAsync(Sample("Photos", "JPG photo.jpg"));
            await Until(() => model.Files[0].NeedsFix, 20, "Crop wasn't offered.");
            model.OpenCropCommand.Execute(model.Files[0]);
            await model.CropPanel!.Loading;
            model.CropPanel.Place = new(0.3, 0.5, 0.5);
            Expect(model.CropPanel is { Failed: false, Picture: not null }, "The picture didn't appear.");
            Picture("crop");
            model.ClosePanelCommand.Execute(null);
            await model.ConvertCommand.ExecuteAsync(null);
            var facts = (await Verify())[0];
            Expect(facts.Width == facts.Height, $"It's {facts.Width} × {facts.Height}.");
            return $"{facts.Width} × {facts.Height}";
        });
        foreach (var (folder, name) in new[] { ("Photos", "JPG photo.jpg"), ("Videos", "MP4 video.mp4") })
        {
            await Check($"Crop to any shape, {name}", async () =>
            {
                var card = Pick(DestinationKind.FormatResize);
                card.Shape = "Free Crop";
                _undo = () => card.Shape = "Original";
                await AddAsync(Sample(folder, name));
                await Until(() => model.Files[0].CanPlaceCrop, 20, "Crop wasn't offered.");
                model.OpenCropCommand.Execute(model.Files[0]);
                await model.CropPanel!.Loading;
                model.CropPanel.Place = new(0.5, 0.5, 0.8, 0.25);
                Picture($"crop-free-{folder}");
                model.ClosePanelCommand.Execute(null);
                await model.ConvertCommand.ExecuteAsync(null);
                var facts = (await Verify())[0];
                Expect(facts.Width > facts.Height * 2, $"It's {facts.Width} × {facts.Height}.");
                return $"{facts.Width} × {facts.Height}";
            });
        }
        foreach (var (folder, name) in new[] { ("Photos", "HEIC photo.heic"), ("Videos", "MOV phone video, H.265.mov"), ("Documents", "PDF letter.pdf") })
        {
            await Check($"Preview, {name}", async () =>
            {
                Pick(DestinationKind.FormatResize);
                await AddAsync(Sample(folder, name));
                model.OpenPreviewCommand.Execute(model.Files[0]);
                await model.PreviewPanel!.Loading;
                Expect(model.PreviewPanel is { Problem: null, Before: not null, After: not null }, model.PreviewPanel.Problem ?? "The pictures didn't appear.");
                Picture($"preview-{folder}");
                var text = $"{model.PreviewPanel.BeforeText}. {model.PreviewPanel.AfterText}";
                model.ClosePanelCommand.Execute(null);
                return text;
            });
        }
    }

    private async Task Metadata()
    {
        _group = "Remove Metadata";
        (string, string)[] files = [("Photos", "HEIC photo.heic"), ("Photos", "JPG photo.jpg"), ("Videos", "MP4 video.mp4"), ("Sound", "MP3 song.mp3")];
        await Check("Everything is removed", async () =>
        {
            Pick(DestinationKind.Everywhere);
            Expect(files.All(f => FileFacts.Read(Sample(f.Item1, f.Item2)).HasDetails), "A sample has nothing to remove.");
            model.RemoveMetadata = true;
            var facts = await ConvertAsync([.. files.Select(f => Sample(f.Item1, f.Item2))]);
            var kept = model.Files.Zip(facts).Where(p => p.Second.HasDetails).Select(p => p.First.Name).ToList();
            Expect(kept.Count == 0, $"Details are left in {string.Join(", ", kept)}.");
            Expect(model.Files.All(f => f.OutputPath!.Contains("_nometa")), "The names don't say so.");
            return "Two photos, a video and a song";
        });
        await Check("Older Excel files become newer ones", async () =>
        {
            Pick(DestinationKind.Everywhere);
            var facts = await ConvertAsync(Sample("Spreadsheets", "Old Excel orders.xls"), Sample("Spreadsheets", "Excel binary orders.xlsb"));
            Expect(model.Files.All(f => f.OutputPath!.EndsWith("_nometa.xlsx")), "They didn't become .xlsx files.");
            Expect(facts.All(f => f.Parts > 0), "The rows aren't there.");
            return FileFacts.CanReadOfficeFiles() ? "Colors and formulas are kept" : "Only the values are kept, because there is no Excel or LibreOffice here";
        });
        if (FileFacts.CanReadOfficeFiles())
        {
            await Check("Older Word and PowerPoint files become newer ones", async () =>
            {
                Pick(DestinationKind.Email);
                await ConvertAsync(Sample("Documents", "Old Word letter.doc"), Sample("Documents", "Old PowerPoint slides.ppt"));
                Expect(Ending(model.Files[0]) == ".docx" && Ending(model.Files[1]) == ".pptx", "They didn't become newer files.");
                return Outcome();
            });
            Pick(DestinationKind.Everywhere);
        }
        await Check("Only the location is removed", async () =>
        {
            (model.RemoveDate, model.RemoveCamera, model.RemoveNames) = (false, false, false);
            var facts = await ConvertAsync(Sample("Photos", "JPG photo.jpg"));
            Expect(facts[0].HasDetails, "The other details are gone too.");
            Expect(model.Files[0].OutputPath!.Contains("_lessmeta"), "The name doesn't say so.");
            return model.MetadataSummary!;
        });
        (model.RemoveDate, model.RemoveCamera, model.RemoveNames) = (true, true, true);
        await Check("The original is replaced, also with a typed name", async () =>
        {
            _undo = () => model.ReplaceOriginals = false;
            model.ReplaceOriginals = true;
            await AddAsync(Sample("Photos", "JPG photo.jpg"), Sample("Videos", "MP4 video.mp4"), Sample("Photos", "HEIC photo.heic"));
            var folder = Path.GetDirectoryName(model.Files[0].Path)!;
            model.RenameCommand.Execute(model.Files[2]);
            model.Files[2].TypedName = "My holiday";
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(model.Files.All(f => f.State == FileState.Done), Outcome());
            Expect(model.Files.All(f => f.OutputPath == f.Path && !FileFacts.Read(f.Path).HasDetails), "A file still has its details.");
            Expect(model.Files.Select(f => f.Name).SequenceEqual(["JPG photo.jpg", "MP4 video.mp4", "My holiday.jpg"]), "The new files have other names.");
            Expect(Directory.GetFiles(folder).Length == 3, "There are other files than expected.");
            return Outcome();
        });
        model.RemoveMetadata = false;
        await Check("The original is replaced without removing its details", async () =>
        {
            _undo = () => model.ReplaceOriginals = false;
            model.ReplaceOriginals = true;
            await AddAsync(Sample("Photos", "HEIC photo.heic"));
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(model.Files[0].State == FileState.Done && model.Files[0].Name == "HEIC photo.jpg", Outcome());
            Expect(FileFacts.Read(model.Files[0].Path).HasDetails, "The new file lost them.");
            Expect(Directory.GetFiles(Path.GetDirectoryName(model.Files[0].Path)!).Length == 1, "The original is still there.");
            return Outcome();
        });
        await Check("Details stay when it's off", async () =>
        {
            Expect((await ConvertAsync(Sample("Photos", "HEIC photo.heic")))[0].HasDetails, "The new file lost them.");
            return "";
        });
    }

    private async Task Problems()
    {
        _group = "When Something Is Wrong";
        await Check("Broken files are explained", async () =>
        {
            Pick(DestinationKind.Everywhere);
            await AddAsync(Directory.GetFiles(Path.Combine(samples, "Should Not Open")));
            await model.ConvertCommand.ExecuteAsync(null);
            Expect(model.Files.All(f => f.IsFailed), "One of them was converted.");
            Picture("broken-files");
            return string.Join(" ", model.Files.Select(f => f.Status));
        });
        await Check("Cancel leaves nothing half-made", async () =>
        {
            var card = Pick(DestinationKind.FormatResize);
            (card.Encoding, card.Quality) = ("AV1", "Highest"); // Slow enough to stop halfway.
            _undo = () => (card.Encoding, card.Quality) = ("H.264", "High");
            await AddAsync([.. Directory.GetFiles(Path.Combine(samples, "Videos"))]);
            var folder = Path.GetDirectoryName(model.Files[0].Path)!;
            var before = Directory.GetFiles(folder).Length;
            var converting = model.ConvertCommand.ExecuteAsync(null);
            await Until(() => model.Files.Any(f => f.IsWorking), 20, "Converting never started.");
            await Task.Delay(300);
            model.CancelCommand.Execute(null);
            await converting;
            var finished = model.Files.Count(f => f.OutputPath is not null);
            Expect(finished < model.Files.Count && model.Notice?.StartsWith("Cancelled") == true, "It didn't stop.");
            Expect(Directory.GetFiles(folder).Length == before + finished, "A half-made file was left.");
            return model.Notice!;
        });
    }

    private async Task Settings()
    {
        _group = "Settings";
        foreach (var (name, pick, expected) in new (string, Action, string)[]
        {
            ("Short Endings", () => model.UsesShortNames = true, "HEIC photo_di.jpg"),
            ("Keep the Original Name", () => model.UsesOriginalNames = true, "HEIC photo.jpg"),
            ("Full Endings", () => model.UsesFullNames = true, "HEIC photo_discord.jpg"),
        })
        {
            await Check($"File Names, {name}", async () =>
            {
                Pick(DestinationKind.Social).Site = "Discord";
                pick();
                await ConvertAsync(Sample("Photos", "HEIC photo.heic"));
                Expect(Path.GetFileName(model.Files[0].OutputPath) == expected, $"It's called {Path.GetFileName(model.Files[0].OutputPath)}.");
                return expected;
            });
        }
        await Check("Save To, WorksThere Folder in Pictures", async () =>
        {
            Pick(DestinationKind.Everywhere);
            model.SavesToPictures = true;
            await ConvertAsync(Sample("Photos", "HEIC photo.heic"));
            var folder = Path.GetDirectoryName(model.Files[0].OutputPath);
            model.SavesToOriginalFolder = true;
            Expect(folder == model.PicturesFolder, $"It's in {folder}.");
            return "";
        });
        await Check("Choices are remembered, and Reset Settings When Closed works", () =>
        {
            var path = Path.Combine(work, "settings.json");
            Pick(DestinationKind.Email);
            model.Appearance.Themes.Single(t => t.Kind == ThemeKind.Forest).IsPicked = true;
            var again = AppSettings.Load(path);
            Expect((again.Destination, again.Theme) == (DestinationKind.Email, ThemeKind.Forest), "They weren't saved.");
            model.ResetsWhenClosed = true;
            again = AppSettings.Load(path);
            Expect((again.Destination, again.Theme) == (DestinationKind.Everywhere, ThemeKind.Forest), "They weren't reset.");
            model.ResetsWhenClosed = false;
            return Task.FromResult("The theme stays, the rest goes back");
        });
        await Check("Every page opens", async () =>
        {
            foreach (var (name, open) in new[] { ("general", model.ShowGeneralCommand), ("appearance", model.ShowAppearanceCommand), ("system", model.ShowSystemCommand), ("feedback", model.ShowFeedbackCommand), ("about", model.ShowAboutCommand) })
            {
                model.OpenSettingsCommand.Execute(null);
                open.Execute(null);
                await Drawn();
                Picture($"settings-{name}");
            }
            model.CloseSettingsCommand.Execute(null);
            return model.Version;
        });
        await Check("Feedback, the screenshot can be pasted", async () =>
        {
            model.OpenSettingsCommand.Execute(null);
            model.ShowFeedbackCommand.Execute(null);
            model.Feedback.AddsScreenshot = true;
            await Drawn();
            Picture("settings-feedback-screenshot");
            var size = model.Feedback.Screenshot?.PixelSize;
            await model.Feedback.CopyScreenshotCommand.ExecuteAsync(null);
            using var pasted = await window.Clipboard!.TryGetBitmapAsync();
            Expect(size is not null && pasted?.PixelSize == size, $"{size} was copied and {pasted?.PixelSize} came back. {model.Feedback.Status}");
            model.Feedback.AddsScreenshot = false;
            model.CloseSettingsCommand.Execute(null);
            return $"{size}";
        });
    }

    private async Task Appearance()
    {
        _group = "Appearance";
        await AddAsync(Sample("Photos", "HEIC photo.heic"), Sample("Videos", "MP4 video.mp4"));
        foreach (var theme in model.Appearance.Themes.Reverse())
        {
            await Check($"The {theme.Name} theme", async () =>
            {
                theme.IsPicked = true;
                await Drawn();
                Picture($"theme-{theme.Name.ToLowerInvariant()}");
                var contrast = model.Appearance.Current.LowestContrast;
                Expect(contrast >= 4.5, $"Some text is hard to read ({contrast:0.0} to 1).");
                return $"Lowest contrast {contrast:0.0} to 1";
            });
        }
        await Check("Every mode with every color", async () =>
        {
            foreach (var mode in model.Appearance.Modes)
            {
                mode.IsPicked = true;
                foreach (var color in model.Appearance.ThemeColors)
                {
                    color.IsPicked = true;
                    Expect(model.Appearance.Current.LowestContrast >= 4.5, $"{mode.Name} with {color.Name} is hard to read.");
                }
                await Drawn();
                Picture($"mode-{mode.Mode.ToString().ToLowerInvariant()}");
            }
            (model.Appearance.Modes[0].IsPicked, model.Appearance.ThemeColors[0].IsPicked) = (true, true);
            return $"{model.Appearance.Modes.Count * model.Appearance.ThemeColors.Count} looks";
        });
    }

    private async Task Windows()
    {
        _group = "Windows";
        await Check("A second copy hands its files to the open window", async () =>
        {
            if (Program.Instance is null || Environment.ProcessPath is not { } app)
                throw new NotTested("Only in the real app");
            model.ClearCommand.Execute(null);
            var photo = CopyOf(Sample("Photos", "HEIC photo.heic"));
            using var copy = Process.Start(app, [photo]);
            await Until(() => model.Files.Any(f => f.Path == photo), 30, "The file didn't arrive.");
            await copy.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return "";
        });
        await Check("“Open in WorksThere” in the right-click menu", async () =>
        {
            if (Program.Instance is null || !model.HasExplorerMenu || !OperatingSystem.IsWindows())
                throw new NotTested("Only in the real app");
            Expect(model.UsesExplorerMenu, "It should be on at first.");
            await model.MainMenuWork;
            Expect(model.IsInMainMenu || !MainMenu.IsPossible, "It's only under “Show more options”.");
            var note = model.ExplorerMenuNote;
            model.UsesExplorerMenu = false;
            Expect(!model.ExplorerMenuFailed, "Windows didn't allow turning it off.");
            await model.MainMenuWork;
            // On again, which is how people have it.
            model.UsesExplorerMenu = true;
            Expect(!model.ExplorerMenuFailed, "Windows didn't allow turning it on.");
            await model.MainMenuWork;
            return note + " It can be turned off and on.";
        });
        await Check("Other programs can be controlled, the way Microsoft Office is", async () =>
        {
            // Most test PCs have no Office. This is a part of Windows that is used in the same way.
            var file = Path.Combine(work, "controlled.txt");
            await Task.Run(() => ControlOtherProgram(file));
            Expect(await File.ReadAllTextAsync(file) == "It works", "The file is wrong.");
            return "";
        });
    }

    // The packaged app keeps all of what this uses. See WorksThere.App.csproj.
    [UnconditionalSuppressMessage("Trimming", "IL2026")]
    [UnconditionalSuppressMessage("Trimming", "IL2072")]
    private static void ControlOtherProgram(string file)
    {
        if (!OperatingSystem.IsWindows())
            throw new NotTested("Only on Windows");
        dynamic files = Activator.CreateInstance(Type.GetTypeFromProgID("Scripting.FileSystemObject", throwOnError: true)!)!;
        dynamic text = files.CreateTextFile(FileName: file, Overwrite: true);
        text.Write("It works");
        text.Close();
        dynamic words = Activator.CreateInstance(Type.GetTypeFromProgID("Scripting.Dictionary", throwOnError: true)!)!;
        words.CompareMode = 1;
        words.Add("Word", 1);
        Expect(words.CompareMode == 1 && words.Count == 1 && words.Exists("WORD"), "A setting wasn't changed.");
        Marshal.FinalReleaseComObject((object)words);
        Marshal.FinalReleaseComObject((object)files);
    }

    private async Task Updates()
    {
        _group = "Updates";
        await Check("A new version is found and downloaded", async () =>
        {
            if (Program.IsFromStore)
                throw new NotTested("The Microsoft Store updates this version");
            if (ReleaseUpdates.PracticeFolder is null)
                throw new NotTested("There is no practice update here");
            await model.Updates.CheckCommand.ExecuteAsync(null);
            Expect(model.Updates.Ready is not null, model.Updates.Status ?? "");
            await Drawn();
            Picture("update");
            return model.Updates.ReadyNote;
        });
    }

    /// <summary>Presses Ctrl+V in the window.</summary>
    private void PressPaste() =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.V, KeyModifiers = KeyModifiers.Control, Source = window });

    /// <summary>False in the automatic tests that draw no real window.</summary>
    private bool HasRealClipboard => window.TryGetPlatformHandle()?.HandleDescriptor == "HWND";

    /// <summary>Lets Windows itself use the clipboard, as another program would.</summary>
    private static string RunPowerShell(string command)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        foreach (var part in new[] { "-NoProfile", "-NonInteractive", "-STA", "-Command", command })
            start.ArgumentList.Add(part);
        using var process = Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Expect(process.ExitCode == 0, "PowerShell couldn't use the clipboard.");
        return text;
    }

    private async Task Check(string name, Func<Task<string>> check)
    {
        window.Title = $"Testing WorksThere, step {++_step}: {name}";
        var clock = Stopwatch.StartNew();
        string result = "Passed", note;
        string? picture = null;
        try
        {
            note = await check();
        }
        catch (NotTested e)
        {
            (result, note) = ("Not Tested", e.Message);
        }
        catch (Exception e)
        {
            // Every other kind of error is exactly what this looks for. The next checks go on.
            (result, note) = ("Failed", e is Problem ? e.Message : e.ToString());
            Failures++;
            picture = $"failed-{_step}";
            Picture(picture);
            picture += ".png";
            model.ClosePanelCommand.Execute(null);
        }
        _undo?.Invoke();
        _undo = null;
        var row = new Row(_group, name, result, note, Math.Round(clock.Elapsed.TotalSeconds, 1), picture);
        File.AppendAllText(Path.Combine(results, "results.jsonl"), JsonSerializer.Serialize(row, PlainJson.Default.Row) + "\n");
    }

    private static void Expect(bool isRight, string problem)
    {
        if (!isRight)
            throw new Problem(problem);
    }

    private static async Task Until(Func<bool> isDone, int seconds, string problem)
    {
        var clock = Stopwatch.StartNew();
        while (!isDone())
        {
            Expect(clock.Elapsed.TotalSeconds < seconds, problem);
            await Task.Delay(50);
        }
    }

    private DestinationCard Pick(DestinationKind kind) => model.SelectedDestination = model.Destinations.Single(d => d.Kind == kind);

    private string Sample(string folder, string name) => Path.Combine(samples, folder, name);

    private string CopyOf(string path)
    {
        var folder = Path.Combine(work, $"step {_step}");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(path));
        if (!File.Exists(copy))
        {
            File.Copy(path, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
        }
        return copy;
    }

    /// <summary>Puts copies of these files in the list, instead of the ones that were there.</summary>
    private async Task AddAsync(params string[] files)
    {
        model.ClearCommand.Execute(null);
        await model.AddPathsAsync(files.Select(CopyOf));
        await Until(() => model.Files.All(f => f.WasSampled), 60, "The files were never looked at.");
    }

    private async Task<List<FileFacts>> ConvertAsync(params string[] files)
    {
        await AddAsync(files);
        await model.ConvertCommand.ExecuteAsync(null);
        return await Verify();
    }

    /// <summary>Opens every new file, and checks that the originals are the same as before.</summary>
    private async Task<List<FileFacts>> Verify()
    {
        List<FileFacts> facts = [];
        foreach (var file in model.Files)
        {
            Expect(file.State == FileState.Done, $"{file.Name}: {file.Status} {file.Details}");
            var path = FirstFile(file);
            try
            {
                facts.Add(await Task.Run(() => FileFacts.Read(path)));
            }
            catch (Exception e)
            {
                throw new Problem($"{Path.GetFileName(path)} doesn't open: {e.Message}");
            }
            var original = Directory.GetFiles(samples, file.Name, SearchOption.AllDirectories)[0];
            Expect(File.ReadAllBytes(original).AsSpan().SequenceEqual(File.ReadAllBytes(file.Path)), $"{file.Name} itself was changed.");
        }
        return facts;
    }

    private void CheckLimit(DestinationCard card)
    {
        foreach (var file in model.Files.Where(f => f.OutputPath is not null && File.Exists(f.OutputPath)))
        {
            var size = new FileInfo(file.OutputPath!).Length;
            Expect(card.LimitBytes is not { } limit || size <= limit, $"{Path.GetFileName(file.OutputPath)} is {Sizes.Describe(size)}.");
        }
    }

    private string Outcome() => string.Join(". ", model.Files.Select(f => f.Status.TrimEnd('.')));

    /// <summary>The new file, or the first one if there are several in a folder, such as the pages of a PDF.</summary>
    private static string FirstFile(FileItem file) =>
        file.OutputPath is { } path && Directory.Exists(path) ? Directory.GetFiles(path).Order().First() : file.OutputPath ?? file.Path;

    private static string Ending(FileItem file) => Path.GetExtension(file.OutputPath ?? file.Path).ToLowerInvariant();

    private static IEnumerable<string?> EncodingsOf(string kind) => kind switch
    {
        "MP4 Video" or "MKV Video" => ["H.264", "H.265", "AV1"],
        "MOV Video" => ["H.264", "H.265"],
        "WebM Video" => ["VP9", "AV1"],
        _ => [null],
    };

    /// <summary>Waits until the window shows the latest change.</summary>
    private static async Task Drawn() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

    private void Picture(string name)
    {
        if (window.Content is not Control content || content.Bounds.Width <= 0)
            return;
        using var picture = new RenderTargetBitmap(new((int)content.Bounds.Width, (int)content.Bounds.Height));
        picture.Render(content);
        picture.Save(Path.Combine(results, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
