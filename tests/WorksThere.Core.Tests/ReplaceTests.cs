using System.Runtime.CompilerServices;
using ImageMagick;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class ReplaceTests : IDisposable
{
    private static readonly string Bin = Directory.CreateTempSubdirectory("worksthere-test-bin-").FullName;
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-replace-test-").FullName;

    /// <summary>Tests that run side by side share the way to the bin, so this one goes by the file's name.</summary>
    [ModuleInitializer]
    internal static void UseOwnBin()
    {
        RealBin = RecycleBin.Send;
        RecycleBin.Send = path =>
        {
            if (Path.GetFileName(path).StartsWith("usb "))
                return RecycleResult.NoBin;
            if (Path.GetFileName(path).StartsWith("busy "))
                return RecycleResult.Failed;
            File.Move(path, InBin(path));
            return RecycleResult.Moved;
        };
    }

    private static Func<string, RecycleResult> RealBin { get; set; } = null!;

    static ReplaceTests() => VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);
    private static string InBin(string path) => Path.Combine(Bin, Path.GetFileName(Path.GetDirectoryName(path)) + " " + Path.GetFileName(path));
    private string[] Names => [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    private static BatchOptions To(DestinationKind kind, MetadataKinds remove = MetadataKinds.All) =>
        new(Destination.All.Single(d => d.Kind == kind), Remove: remove, Replace: true);

    private static BatchOptions ToDiscord() =>
        new(SocialSite.Get(SocialSiteKind.Discord).For(SocialSite.Get(SocialSiteKind.Discord).Choices[0]), Remove: MetadataKinds.All, Replace: true);

    private static ConversionResult Run(BatchOptions options, string path, Action? started = null)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => started?.Invoke(), (_, r) => result = r, TestContext.Current.CancellationToken);
        return result!;
    }

    private static (List<ConversionResult> Files, ConversionResult? Together) RunIn(BatchOptions options, string[] paths, string?[] folders, string?[]? names = null)
    {
        var results = new List<ConversionResult>();
        var together = BatchConverter.Run(paths, options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken, names: names, folders: folders);
        return (results, together);
    }

    private string Folder(string name) => Directory.CreateDirectory(At(name)).FullName;

    [Fact]
    public void A_new_file_in_its_own_folder_keeps_the_original_name_when_replacing()
    {
        var other = Folder("other");
        File.WriteAllText(Path.Combine(other, "taken.jpg"), "someone else's");
        string[] paths = [Photo("a.jpg"), Photo("b.JPG"), Photo("c.png", MagickFormat.Png), Photo("taken.jpg"), Photo("e.jpg")];

        var (results, _) = RunIn(ToDiscord(), paths, [other, other, other, other, other], [null, null, null, null, "E"]);

        Assert.All(results, r => Assert.True(r.ReplacedOriginal, r.Message));
        Assert.Equal(["a.jpg", "b.JPG", Path.GetFileName(results[2].OutputPath), "taken (2).jpg", "E.jpg"], results.Select(r => Path.GetFileName(r.OutputPath)));
        Assert.StartsWith("c.", Path.GetFileName(results[2].OutputPath));
        Assert.All(results, r => Assert.Equal(other, Path.GetDirectoryName(r.OutputPath)));
        Assert.Equal("someone else's", File.ReadAllText(Path.Combine(other, "taken.jpg")));
        Assert.Empty(Names);
    }

    [Fact]
    public void A_file_that_already_works_is_copied_to_its_own_folder()
    {
        var other = Folder("other");
        var options = To(DestinationKind.Everywhere, MetadataKinds.None) with { Replace = false };
        var (results, _) = RunIn(options, [Photo("a.jpg"), Photo("b.jpg"), Photo("c.jpg")], [other, null, _folder]);

        Assert.Equal([Outcome.Converted, Outcome.AlreadyWorks, Outcome.AlreadyWorks], results.Select(r => r.Outcome));
        Assert.Equal(Path.Combine(other, "a.jpg"), results[0].OutputPath);
        Assert.Contains("only copied", results[0].Message);
        Assert.Equal(["a.jpg", "b.jpg", "c.jpg"], Names);
    }

    [Fact]
    public void A_folder_that_is_gone_is_explained_and_the_original_stays()
    {
        var (results, _) = RunIn(ToDiscord(), [Photo("a.jpg")], [At("gone")]);
        Assert.Contains("isn't there anymore", results[0].Message);
        Assert.Equal(["a.jpg"], Names);
        Assert.False(Directory.Exists(At("gone")));
    }

    [Fact]
    public void A_zip_and_a_combined_pdf_go_to_the_folder_of_their_first_file()
    {
        var (first, second) = (Folder("first"), Folder("second"));
        string[] paths = [Photo("a.jpg"), Photo("b.jpg")];
        Assert.Equal(first, Path.GetDirectoryName(RunIn(To(DestinationKind.Email) with { Zip = true }, paths, [first, second]).Together!.OutputPath));
        Assert.Equal(first, Path.GetDirectoryName(RunIn(
            To(DestinationKind.FormatResize) with { Pdf = new() { Combine = true } }, paths, [first, second]).Together!.OutputPath));
        Assert.Empty(Directory.GetFiles(second));
    }

    private string Photo(string name, MagickFormat format = MagickFormat.Jpeg, int pictures = 1)
    {
        using var images = new MagickImageCollection();
        for (var i = 0; i < pictures; i++)
        {
            var image = new MagickImage(i == 0 ? MagickColors.Red : MagickColors.Blue, 300, 200);
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Artist, "Secret Person");
            image.SetProfile(exif);
            images.Add(image);
        }
        File.WriteAllBytes(At(name), images.ToByteArray(format));
        return At(name);
    }

    private string Video(string name, params string[] extra)
    {
        var (worked, text) = VideoTool.Run(
            ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=30:d=1", "-f", "lavfi", "-i", "sine=d=1", "-pix_fmt", "yuv420p",
                "-metadata", "title=Secret", .. extra, At(name)], TestContext.Current.CancellationToken);
        Assert.True(worked, text);
        return At(name);
    }

    private void AssertReplaced(ConversionResult result, string original, byte[] before, string name, bool keepsDetails = false)
    {
        Assert.True(result.ReplacedOriginal, result.Message);
        Assert.Equal((Outcome.Converted, At(name)), (result.Outcome, result.OutputPath));
        Assert.Equal([name], Names);
        Assert.Equal(before, File.ReadAllBytes(InBin(original)));
        Assert.Equal(keepsDetails, File.ReadAllText(At(name)).Contains("Secret"));
    }

    private void AssertKept(ConversionResult result, string original, byte[] before, string reason)
    {
        Assert.False(result.ReplacedOriginal);
        Assert.Equal(Outcome.Converted, result.Outcome);
        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.NotEqual(original, result.OutputPath);
        Assert.True(File.Exists(result.OutputPath));
        Assert.Contains($"The original is still there, because {reason}.", result.Message);
    }

    [Theory]
    [InlineData("beach.jpg", "beach.jpg")]
    [InlineData("beach.JPEG", "beach.JPEG")]
    [InlineData("beach.webp", "beach.jpg")]
    public void A_photo_is_replaced_without_an_ending(string name, string expected)
    {
        var path = Photo(name, name.EndsWith("webp") ? MagickFormat.WebP : MagickFormat.Jpeg);
        var before = File.ReadAllBytes(path);
        AssertReplaced(Run(To(DestinationKind.Everywhere), path), path, before, expected);
    }

    [Fact]
    public void A_photo_can_be_replaced_and_keep_its_details()
    {
        var path = Photo("beach.webp", MagickFormat.WebP);
        var before = File.ReadAllBytes(path);
        AssertReplaced(Run(To(DestinationKind.Everywhere, MetadataKinds.None), path), path, before, "beach.jpg", keepsDetails: true);
    }

    [Fact]
    public void A_video_for_discord_gets_the_originals_name()
    {
        var path = Video("beach.mov");
        var before = File.ReadAllBytes(path);
        // Whatever Settings say about names and folders, replacing means the same place.
        AssertReplaced(Run(ToDiscord() with { SaveFolder = At("elsewhere") }, path), path, before, "beach.mp4");
    }

    [Theory]
    [InlineData("beach.webp")]
    [InlineData("beach.jpg")]
    public void Names_without_endings_dont_get_a_number(string name)
    {
        var path = Photo(name, name.EndsWith("webp") ? MagickFormat.WebP : MagickFormat.Jpeg);
        var before = File.ReadAllBytes(path);
        AssertReplaced(Run(To(DestinationKind.Everywhere) with { NameStyle = NameStyle.Original }, path), path, before, "beach.jpg");
    }

    [Fact]
    public void Another_file_with_the_name_is_never_touched()
    {
        var path = Photo("beach.webp", MagickFormat.WebP);
        File.WriteAllText(At("beach.jpg"), "someone else's");
        var result = Run(To(DestinationKind.Everywhere), path);
        Assert.Equal((true, At("beach (2).jpg")), (result.ReplacedOriginal, result.OutputPath));
        Assert.Equal("someone else's", File.ReadAllText(At("beach.jpg")));
    }

    [Theory]
    [InlineData("a.webp", "Trip", "Trip.jpg")]
    [InlineData("a.jpeg", "Trip", "Trip.jpg")]
    [InlineData("beach.jpg", "Beach", "Beach.jpg")] // Windows sees one name here.
    public void A_typed_name_wins_and_the_original_still_goes(string name, string typed, string expected)
    {
        var path = Photo(name, name.EndsWith("webp") ? MagickFormat.WebP : MagickFormat.Jpeg);
        var before = File.ReadAllBytes(path);
        AssertReplaced(RunNamed(name.EndsWith("webp") ? To(DestinationKind.Everywhere) : ToDiscord(), path, typed), path, before, expected);
    }

    [Fact]
    public void A_typed_name_that_is_taken_gets_a_number()
    {
        var path = Photo("a.jpg");
        File.WriteAllText(At("Trip.jpg"), "someone else's");
        var result = RunNamed(To(DestinationKind.Everywhere), path, "Trip");
        Assert.Equal((true, At("Trip (2).jpg")), (result.ReplacedOriginal, result.OutputPath));
        Assert.Equal(["Trip (2).jpg", "Trip.jpg"], Names);
        Assert.Equal("someone else's", File.ReadAllText(At("Trip.jpg")));
    }

    [Fact]
    public void A_typed_name_keeps_an_original_that_cant_go_to_the_bin()
    {
        var path = Photo("usb a.jpg");
        var before = File.ReadAllBytes(path);
        var result = RunNamed(To(DestinationKind.Everywhere), path, "Trip");
        AssertKept(result, path, before, "this drive has no Recycle Bin for it");
        Assert.Equal(At("Trip.jpg"), result.OutputPath);
    }

    [Fact]
    public void A_file_that_needs_no_converting_only_gets_the_typed_name()
    {
        var path = At("notes.txt");
        File.WriteAllText(path, "Hello");
        var before = File.ReadAllBytes(path);
        var result = RunNamed(To(DestinationKind.Everywhere), path, "Trip");
        AssertReplaced(result, path, before, "Trip.txt");
        Assert.Equal(before, File.ReadAllBytes(result.OutputPath!));
    }

    private static ConversionResult RunNamed(BatchOptions options, string path, string name)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken, names: [name]);
        return result!;
    }

    [Theory]
    [InlineData("usb beach.jpg", "this drive has no Recycle Bin for it")]
    [InlineData("busy beach.jpg", "Windows couldn't move it to the Recycle Bin. Another program may be using it")]
    public void The_original_stays_when_it_cant_go_to_the_bin(string name, string reason)
    {
        var path = Photo(name);
        AssertKept(Run(To(DestinationKind.Everywhere), path), path, File.ReadAllBytes(path), reason);
        Assert.Equal(2, Names.Length);
        Assert.Contains(Path.GetFileNameWithoutExtension(name) + "_nometa.jpg", Names);
    }

    [Fact]
    public void Protected_and_linked_originals_stay()
    {
        var path = Photo("beach.jpg");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        AssertKept(Run(To(DestinationKind.Everywhere), path), path, File.ReadAllBytes(path), "it's write-protected");
        File.SetAttributes(path, FileAttributes.Normal);
        if (OperatingSystem.IsWindows())
            return; // Making links needs special rights there.
        var link = At("link.jpg");
        File.CreateSymbolicLink(link, path);
        AssertKept(Run(To(DestinationKind.Everywhere), link), link, File.ReadAllBytes(path), "it's a link to another file");
    }

    [Fact]
    public void Nothing_besides_hidden_details_is_lost()
    {
        var picked = To(DestinationKind.FormatResize);
        var pages = Photo("pages.tiff", MagickFormat.Tiff, pictures: 2);
        AssertKept(Run(picked, pages), pages, File.ReadAllBytes(pages), "it has more pictures");

        var video = Video("beach.mp4");
        AssertKept(Run(picked with { VideoFormat = VideoFormat.Mp3 }, video), video, File.ReadAllBytes(video), "the new file is another kind");
        AssertKept(Run(picked with { VideoFormat = VideoFormat.Gif }, video), video, File.ReadAllBytes(video), "a GIF has no sound");

        var tracks = Video("tracks.mkv", "-map", "0", "-map", "1", "-map", "1");
        AssertKept(Run(picked, tracks), tracks, File.ReadAllBytes(tracks), "it has more sound tracks or subtitles");

        var photo = Photo("photo.jpg");
        AssertKept(Run(picked with { Pdf = new() }, photo), photo, File.ReadAllBytes(photo), "the new file is another kind");

        File.WriteAllText(At("page.html"), "<html><head><meta name=\"author\" content=\"Me\"></head><body><p>Hi</p></body></html>");
        AssertKept(Run(picked with { TextFormat = TextFormat.PlainText }, At("page.html")), At("page.html"), File.ReadAllBytes(At("page.html")), "the new file is another kind");
    }

    [Fact]
    public void A_file_that_was_changed_meanwhile_stays()
    {
        var path = Video("beach.mp4");
        var changed = false;
        ConversionResult? result = null;
        BatchConverter.Run([path], To(DestinationKind.FormatResize) with { Quality = PhotoQuality.Low }, _ => { }, (_, r) => result = r,
            TestContext.Current.CancellationToken, (_, _) =>
            {
                if (!changed)
                    File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(1));
                changed = true;
            });
        Assert.True(changed);
        AssertKept(result!, path, File.ReadAllBytes(path), "it was changed in the meantime");
    }

    [Fact]
    public void Failures_cancelling_and_other_choices_leave_the_original_alone()
    {
        var broken = At("broken.jpg");
        File.WriteAllText(broken, "not a photo");
        Assert.Equal(Outcome.Failed, Run(To(DestinationKind.Everywhere), broken).Outcome);
        Assert.Equal(["broken.jpg"], Names);
        File.Delete(broken);

        var video = Video("beach.mp4");
        var before = File.ReadAllBytes(video);
        using (var stop = new CancellationTokenSource())
        {
            Assert.ThrowsAny<OperationCanceledException>(() => BatchConverter.Run(
                [video], To(DestinationKind.FormatResize) with { Quality = PhotoQuality.Low }, _ => { }, (_, _) => { }, stop.Token, (_, _) => stop.Cancel()));
        }
        Assert.Equal(["beach.mp4"], Names);
        Assert.Equal(before, File.ReadAllBytes(video));

        // The video already works as it is, and the photo's new file is inside another one.
        Assert.Equal((Outcome.AlreadyWorks, false), Run(To(DestinationKind.FormatResize, MetadataKinds.None), video) is var same ? (same.Outcome, same.ReplacedOriginal) : default);
        var photo = Photo("photo.jpg");
        Run(To(DestinationKind.Email) with { Zip = true }, photo);
        Run(To(DestinationKind.FormatResize) with { Pdf = new(Combine: true) }, photo);
        Assert.True(File.Exists(photo) && File.Exists(video));
    }

    [Fact]
    public void A_preview_never_replaces_anything()
    {
        foreach (var path in (string[])[Photo("photo.jpg"), Video("beach.mp4")])
        {
            var before = File.ReadAllBytes(path);
            var (_, problem) = PreviewMaker.Make(path, ToDiscord() with { Quality = PhotoQuality.Low }, 1, ShapeFix.LeaveAsIs, null, null, cancel: TestContext.Current.CancellationToken);
            Assert.Null(problem);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        Assert.Equal(["beach.mp4", "photo.jpg"], Names);
    }

    [Fact]
    public void The_real_recycle_bin_works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has it.");
        var path = Photo("beach é.jpg");
        var size = new FileInfo(path).Length;
        Assert.Equal(RecycleResult.Moved, RealBin(path));
        Assert.False(File.Exists(path));
        // Files in the bin have other names, but the same content.
        var bin = Path.Combine(Path.GetPathRoot(path)!, "$Recycle.Bin");
        var found = Directory.EnumerateFiles(bin, "$R*.jpg", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true })
            .Where(f => new FileInfo(f).Length == size).ToList();
        Assert.NotEmpty(found);

        var open = Photo("open.jpg");
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(RecycleResult.Failed, RealBin(open));
        Assert.True(File.Exists(open));
    }
}
