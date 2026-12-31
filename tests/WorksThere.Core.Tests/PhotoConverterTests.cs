using ImageMagick;
using ImageMagick.Drawing;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class PhotoConverterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>
    /// A made-up phone photo, stored sideways with a rotation tag, a date and a location.
    /// Upright it is 480 × 640: red, green / blue, yellow.
    /// </summary>
    private string PhonePhoto(string name = "IMG_0001.HEIC")
    {
        var path = Path.Combine(_folder, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", "sideways.heic"), path);
        return path;
    }

    private string Save(MagickImage image, string name, MagickFormat format)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, image.ToByteArray(format));
        return path;
    }

    /// <summary>Random noise is the hardest thing to compress, so it tests the size limits.</summary>
    private string NoisePhoto(string name, uint size, MagickFormat format = MagickFormat.Png)
    {
        using var image = new MagickImage(MagickColors.Gray, size, size);
        image.AddNoise(NoiseType.Random);
        return Save(image, name, format);
    }

    private static PhotoRecipe To(PhotoFormat format, long? max = null, MetadataKinds remove = MetadataKinds.None, bool upright = false) =>
        new(format, new HashSet<PhotoFormat> { format }, max, remove, upright);

    private static ConversionResult Convert(string path, PhotoRecipe recipe) =>
        PhotoConverter.Convert(path, recipe, TestContext.Current.CancellationToken);

    private static void AssertColor(MagickImage image, int x, int y, byte r, byte g, byte b)
    {
        var color = image.GetPixels().GetPixel(x, y).ToColor()!;
        Assert.True(Math.Abs(color.R - r) < 12 && Math.Abs(color.G - g) < 12 && Math.Abs(color.B - b) < 12,
            $"Expected about ({r},{g},{b}) at {x},{y} but got ({color.R},{color.G},{color.B}).");
    }

    [Theory]
    [InlineData(PhotoFormat.Jpeg, ".jpg")]
    [InlineData(PhotoFormat.Png, ".png")]
    [InlineData(PhotoFormat.WebP, ".webp")]
    public void Heic_becomes_an_upright_photo_with_its_date_and_colors(PhotoFormat format, string extension)
    {
        var input = PhonePhoto();
        var before = File.ReadAllBytes(input);

        var result = Convert(input, To(format));

        Assert.Equal(Outcome.Converted, result.Outcome);
        Assert.Equal(Path.Combine(_folder, "IMG_0001" + extension), result.OutputPath);
        Assert.Equal(before, File.ReadAllBytes(input));

        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal((480u, 640u), (output.Width, output.Height));
        Assert.True(output.Orientation is ImageMagick.Orientation.TopLeft or ImageMagick.Orientation.Undefined);
        AssertColor(output, 100, 100, 200, 30, 30);
        AssertColor(output, 380, 100, 30, 160, 30);
        AssertColor(output, 100, 540, 30, 30, 200);
        AssertColor(output, 380, 540, 220, 200, 30);

        var exif = output.GetExifProfile()!;
        Assert.Equal("2026:07:04 12:34:56", exif.GetValue(ExifTag.DateTimeOriginal)!.Value);
        Assert.NotNull(exif.GetValue(ExifTag.GPSLatitude));
    }

    [Theory]
    [InlineData(PhotoFormat.Jpeg)]
    [InlineData(PhotoFormat.Png)]
    [InlineData(PhotoFormat.WebP)]
    public void Location_can_be_removed_while_the_date_stays(PhotoFormat format)
    {
        var result = Convert(PhonePhoto(), To(format, remove: MetadataKinds.Location));

        using var output = new MagickImage(result.OutputPath!);
        var exif = output.GetExifProfile()!;
        Assert.DoesNotContain(exif.Values, v => v.Tag.ToString().StartsWith("GPS"));
        Assert.NotNull(exif.GetValue(ExifTag.DateTimeOriginal));
        Assert.DoesNotContain(output.AttributeNames, n => n.Contains("GPS", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A JPG with something in every place that can hold private details.</summary>
    private string DetailedPhoto(string name, MagickFormat format)
    {
        using var image = new MagickImage(MagickColors.Teal, 60, 40);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSDateStamp, "2026:07:04");
        exif.SetValue(ExifTag.DateTimeOriginal, "2026:07:04 12:34:56");
        exif.SetValue(ExifTag.OffsetTimeOriginal, "+02:00");
        exif.SetValue(ExifTag.Model, "SecretCam");
        exif.SetValue(ExifTag.SerialNumber, "SN12345");
        exif.SetValue(ExifTag.MakerNote, "makernote-secret"u8.ToArray());
        exif.SetValue(ExifTag.Artist, "Private Person");
        exif.SetValue(ExifTag.ImageDescription, "secret caption");
        image.SetProfile(exif);
        image.SetProfile(new ImageProfile("xmp", "<x:xmpmeta xmlns:x='adobe:ns:meta/'>xmp-secret</x:xmpmeta>"u8.ToArray()));
        image.SetProfile(ColorProfiles.SRGB);
        image.SetAttribute("comment", "comment-secret");
        return Save(image, name, format);
    }

    [Theory]
    [InlineData(PhotoFormat.Jpeg)]
    [InlineData(PhotoFormat.Png)]
    [InlineData(PhotoFormat.WebP)]
    public void Removing_all_metadata_leaves_only_the_picture_and_its_colors(PhotoFormat format)
    {
        var input = DetailedPhoto("detailed.jpg", MagickFormat.Jpeg);
        File.SetLastWriteTimeUtc(input, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        var result = Convert(input, To(format, remove: MetadataKinds.All));

        Assert.Equal(Outcome.Converted, result.Outcome);
        using var output = new MagickImage(result.OutputPath!);
        Assert.DoesNotContain(output.ProfileNames, n => n != "icc");
        var raw = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(result.OutputPath!));
        Assert.DoesNotContain("secret", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Private Person", raw);
        Assert.DoesNotContain("2026", raw);
        Assert.NotEqual(2020, File.GetLastWriteTimeUtc(result.OutputPath!).Year);

        // The result is clean, so doing it again finds nothing to remove.
        Assert.Equal(Outcome.AlreadyWorks, Convert(result.OutputPath!, To(format, remove: MetadataKinds.All)).Outcome);
    }

    [Theory]
    [InlineData(MetadataKinds.Location, "DateTimeOriginal,Model,Artist")]
    [InlineData(MetadataKinds.DateTaken, "GPSLatitudeRef,Model,Artist")]
    [InlineData(MetadataKinds.Camera, "GPSLatitudeRef,DateTimeOriginal,Artist")]
    [InlineData(MetadataKinds.NamesAndNotes, "GPSLatitudeRef,DateTimeOriginal,Model")]
    public void Advanced_choices_remove_only_that_kind(MetadataKinds kinds, string kept)
    {
        var result = Convert(DetailedPhoto("detailed.jpg", MagickFormat.Jpeg), To(PhotoFormat.Jpeg, remove: kinds));

        using var output = new MagickImage(result.OutputPath!);
        var tags = output.GetExifProfile()!.Values.Select(v => v.Tag.ToString()).ToHashSet();
        string[] all = ["GPSLatitudeRef", "DateTimeOriginal", "Model", "Artist"];
        Assert.Equal(kept.Split(','), all.Where(tags.Contains));
        if (kinds == MetadataKinds.DateTaken)
            Assert.DoesNotContain("GPSDateStamp", tags);

        // These can repeat any detail, so they always go.
        Assert.DoesNotContain("MakerNote", tags);
        Assert.False(output.HasProfile("xmp"));
        Assert.Null(output.GetAttribute("comment"));
    }

    [Fact]
    public void Png_with_hidden_notes_is_not_treated_as_clean()
    {
        using var image = new MagickImage(MagickColors.Teal, 60, 40);
        image.SetAttribute("Author", "Private Person");
        var input = Save(image, "notes.png", MagickFormat.Png);

        Assert.Equal(Outcome.AlreadyWorks, Convert(input, To(PhotoFormat.Png)).Outcome);
        var result = Convert(input, To(PhotoFormat.Png, remove: MetadataKinds.All));

        Assert.Equal(Outcome.Converted, result.Outcome);
        Assert.DoesNotContain("Private Person", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(result.OutputPath!)));
    }

    [Fact]
    public void Read_only_folder_saves_to_the_fallback_instead()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || Environment.UserName != "root", "root can write anywhere.");
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "locked")).FullName;
        var input = PhonePhoto(Path.Combine("locked", "photo.heic"));
        var fallback = Path.Combine(_folder, "Pictures", "WorksThere");
        var recipe = To(PhotoFormat.Jpeg) with { FallbackFolder = fallback };

        SetWritable(folder, false);
        try
        {
            var result = Convert(input, recipe);

            Assert.Equal(Outcome.Converted, result.Outcome);
            Assert.Equal(Path.Combine(fallback, "photo.jpg"), result.OutputPath);
            Assert.Contains("Pictures > WorksThere", result.Message);
            Assert.Single(Directory.GetFiles(folder));

            var stuck = Convert(input, recipe with { FallbackFolder = Path.Combine(folder, "inside") });
            Assert.Equal(Outcome.Failed, stuck.Outcome);
            Assert.Contains("didn't allow saving", stuck.Message);
        }
        finally
        {
            SetWritable(folder, true);
        }
    }

    private static void SetWritable(string folder, bool writable)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute
                | (writable ? UnixFileMode.UserWrite : 0));
            return;
        }
        // *S-1-1-0 is "Everyone" in every language; WD and AD are adding files and folders.
        string[] arguments = writable ? [folder, "/remove:d", "*S-1-1-0"] : [folder, "/deny", "*S-1-1-0:(WD,AD)"];
        using var icacls = System.Diagnostics.Process.Start("icacls", arguments);
        icacls.WaitForExit();
        Assert.Equal(0, icacls.ExitCode);
    }

    [Fact]
    public void Nothing_is_ever_overwritten()
    {
        var input = PhonePhoto("photo.heic");
        var taken = Path.Combine(_folder, "photo.jpg");
        File.WriteAllText(taken, "keep me");

        var first = Convert(input, To(PhotoFormat.Jpeg));
        var second = Convert(input, To(PhotoFormat.Jpeg));

        Assert.Equal("keep me", File.ReadAllText(taken));
        Assert.EndsWith("photo (2).jpg", first.OutputPath);
        Assert.EndsWith("photo (3).jpg", second.OutputPath);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Theory]
    [InlineData("50% off [1] #é 写真.heic")]
    [InlineData("jpg:photo.name.with.dots.heic")]
    public void Unusual_file_names_work(string name)
    {
        if (OperatingSystem.IsWindows())
            name = name.Replace(':', '_');
        var result = Convert(PhonePhoto(name), To(PhotoFormat.Jpeg));
        Assert.Equal(Path.Combine(_folder, Path.ChangeExtension(name, ".jpg")), result.OutputPath);
    }

    [Theory]
    [InlineData(PhotoFormat.Jpeg, 2_000_000)]
    [InlineData(PhotoFormat.Jpeg, 200_000)]
    [InlineData(PhotoFormat.Jpeg, 60_000)]
    [InlineData(PhotoFormat.WebP, 200_000)]
    [InlineData(PhotoFormat.Png, 500_000)]
    public void Result_fits_the_limit(PhotoFormat format, long max)
    {
        var result = Convert(NoisePhoto("noise.bmp", 1500, MagickFormat.Bmp), To(format, max));

        Assert.Equal(Outcome.Converted, result.Outcome);
        var size = new FileInfo(result.OutputPath!).Length;
        Assert.Equal(size, result.OutputBytes);
        Assert.InRange(size, max / 2, max); // Fits, without throwing away much more than needed.
    }

    [Fact]
    public void Impossible_limit_fails_and_leaves_nothing_behind()
    {
        var result = Convert(NoisePhoto("noise.png", 800), To(PhotoFormat.Jpeg, 1_000));

        Assert.Equal(Outcome.Failed, result.Outcome);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Photo_that_already_works_is_left_alone()
    {
        var input = NoisePhoto("photo.jpg", 200, MagickFormat.Jpeg);
        var result = Convert(input, To(PhotoFormat.Jpeg, 5_000_000, remove: MetadataKinds.Location, upright: true));

        Assert.Equal(Outcome.AlreadyWorks, result.Outcome);
        Assert.Equal(input, result.OutputPath);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Jpg_is_converted_when_it_has_a_location_to_remove_or_is_sideways()
    {
        using var image = new MagickImage(MagickColors.Teal, 300, 200);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        image.SetProfile(exif);
        image.Orientation = ImageMagick.Orientation.RightTop;
        var input = Save(image, "tagged.jpg", MagickFormat.Jpeg);

        Assert.Equal(Outcome.AlreadyWorks, Convert(input, To(PhotoFormat.Jpeg)).Outcome);
        Assert.Equal(Outcome.Converted, Convert(input, To(PhotoFormat.Jpeg, remove: MetadataKinds.Location)).Outcome);

        var upright = Convert(input, To(PhotoFormat.Jpeg, upright: true));
        Assert.Equal(Outcome.Converted, upright.Outcome);
        using var output = new MagickImage(upright.OutputPath!);
        Assert.Equal((200u, 300u), (output.Width, output.Height));
    }

    [Fact]
    public void Wide_colors_become_srgb_and_look_the_same()
    {
        using var image = new MagickImage(new MagickColor(120, 150, 100), 50, 50);
        image.SetProfile(ColorProfiles.AdobeRGB1998);
        var result = Convert(Save(image, "wide.png", MagickFormat.Png), To(PhotoFormat.Jpeg));

        using var output = new MagickImage(result.OutputPath!);
        Assert.Contains("sRGB", output.GetColorProfile()!.Description);
        using var expected = new MagickImage(new MagickColor(120, 150, 100), 1, 1);
        expected.SetProfile(ColorProfiles.AdobeRGB1998);
        expected.TransformColorSpace(ColorProfiles.SRGB);
        var color = expected.GetPixels().GetPixel(0, 0).ToColor()!;
        Assert.NotEqual(120, color.R);
        AssertColor(output, 25, 25, color.R, color.G, color.B);
    }

    [Fact]
    public void Transparent_areas_become_white_in_a_jpg()
    {
        using var image = new MagickImage(MagickColors.Transparent, 40, 40);
        var result = Convert(Save(image, "clear.png", MagickFormat.Png), To(PhotoFormat.Jpeg));

        using var output = new MagickImage(result.OutputPath!);
        AssertColor(output, 20, 20, 255, 255, 255);
    }

    [Theory]
    [InlineData(MagickFormat.Tiff, "scan.tif")]
    [InlineData(MagickFormat.Bmp, "old.bmp")]
    [InlineData(MagickFormat.WebP, "web.webp")]
    [InlineData(MagickFormat.Avif, "web.avif")]
    [InlineData(MagickFormat.Png, "wrong-name.heic")]
    public void Other_formats_open(MagickFormat format, string name)
    {
        using var image = new MagickImage(MagickColors.Teal, 64, 48);
        var result = Convert(Save(image, name, format), To(PhotoFormat.Jpeg));

        Assert.Equal(Outcome.Converted, result.Outcome);
        using var output = new MagickImage(result.OutputPath!);
        AssertColor(output, 30, 20, 0, 128, 128);
    }

    [Fact]
    public void Extra_pages_are_mentioned()
    {
        var path = Path.Combine(_folder, "scan.tiff");
        using (var pages = new MagickImageCollection())
        {
            pages.Add(new MagickImage(MagickColors.Red, 30, 30));
            pages.Add(new MagickImage(MagickColors.Blue, 30, 30));
            File.WriteAllBytes(path, pages.ToByteArray(MagickFormat.Tiff));
        }

        var result = Convert(path, To(PhotoFormat.Jpeg));

        Assert.Contains("Only the first", result.Message);
        using var output = new MagickImage(result.OutputPath!);
        AssertColor(output, 15, 15, 255, 0, 0);
    }

    [Theory]
    [InlineData("notes.jpg", "just text")]
    [InlineData("empty.heic", "")]
    [InlineData("drawing.svg", "<svg xmlns='http://www.w3.org/2000/svg'><image href='http://example.com/x.png'/></svg>")]
    [InlineData("raw.nef", "II*\0 camera raw")]
    public void Files_that_are_not_photos_fail_politely(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);

        var result = Convert(path, To(PhotoFormat.Jpeg));

        Assert.Equal(Outcome.Failed, result.Outcome);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Cut_off_photos_are_reported()
    {
        var heic = PhonePhoto("cut.heic");
        File.WriteAllBytes(heic, File.ReadAllBytes(heic)[..1500]);
        Assert.Equal(Outcome.Failed, Convert(heic, To(PhotoFormat.Jpeg)).Outcome);

        var jpg = NoisePhoto("cut.jpg", 300, MagickFormat.Jpeg);
        var bytes = File.ReadAllBytes(jpg);
        File.WriteAllBytes(jpg, bytes[..(bytes.Length / 2)]);
        Assert.Contains("damaged", Convert(jpg, To(PhotoFormat.Png)).Message);
    }

    [Fact]
    public void Missing_file_fails_politely() =>
        Assert.Equal(Outcome.Failed, Convert(Path.Combine(_folder, "gone.heic"), To(PhotoFormat.Jpeg)).Outcome);

    private Dictionary<int, ConversionResult> RunBatch(IReadOnlyList<string> paths, BatchOptions options)
    {
        var results = new Dictionary<int, ConversionResult>();
        BatchConverter.Run(paths, options, _ => { }, results.Add, TestContext.Current.CancellationToken);
        return results;
    }

    private static Destination Get(DestinationKind kind) =>
        kind == DestinationKind.Social ? On(SocialSiteKind.Discord) : Destination.All.Single(d => d.Kind == kind);

    private static Destination On(SocialSiteKind site, int choice = 0) =>
        SocialSite.Get(site).For(SocialSite.Get(site).Choices[choice]);

    [Fact]
    public void Email_photos_fit_together()
    {
        var email = Get(DestinationKind.Email) with { LimitBytes = 900_000 };
        string[] paths = [PhonePhoto(), NoisePhoto("a.png", 1000), NoisePhoto("b.png", 1000)];

        var results = RunBatch(paths, new(email));

        Assert.All(results.Values, r => Assert.Equal(Outcome.Converted, r.Outcome));
        Assert.InRange(results.Values.Sum(r => r.OutputBytes), 450_000, 900_000);
        Assert.True(results[2].OutputBytes > 300_000); // The small first photo left room for this one.
    }

    [Fact]
    public void Email_photos_can_keep_their_format_or_all_become_jpg()
    {
        var email = Get(DestinationKind.Email);
        string[] paths = [PhonePhoto(), NoisePhoto("a.png", 300), NoisePhoto("b.webp", 300, MagickFormat.WebP), NoisePhoto("c.jfif", 300, MagickFormat.Jpeg)];
        var keep = new BatchOptions(email, KeepsPhotoFormat: true);

        foreach (var (i, result) in RunBatch(paths, keep))
        {
            Assert.Equal((Outcome.AlreadyWorks, paths[i]), (result.Outcome, result.OutputPath));
            Assert.True(FileSample.Take(paths[i], TestContext.Current.CancellationToken)!.EstimateFor(keep)!.Unchanged);
        }

        // Ones that have to change keep it too, apart from HEIC, which the app can't save.
        string[] Endings(BatchOptions options) => [.. RunBatch(paths, options).OrderBy(r => r.Key).Select(r => Path.GetExtension(r.Value.OutputPath!))];
        Assert.Equal([".jpg", ".png", ".webp", ".jfif"], Endings(keep with { Remove = MetadataKinds.All }));
        var small = RunBatch([NoisePhoto("large.png", 1000)], keep with { LimitBytes = 900_000 })[0];
        Assert.Equal((Outcome.Converted, ".png"), (small.Outcome, Path.GetExtension(small.OutputPath)));
        Assert.InRange(small.OutputBytes, 450_000, 900_000);

        Assert.Equal([".jpg", ".jpg", ".jpg", ".jpg"], Endings(new(email with { AcceptedAsIs = new HashSet<PhotoFormat> { PhotoFormat.Jpeg } })));
        Assert.Equal([".jpg", ".png", ".jpg", ".jpg"], Endings(new(email)));
    }

    [Fact]
    public void Form_uses_the_typed_limit_and_one_failure_does_not_stop_the_rest()
    {
        var bad = Path.Combine(_folder, "bad.heic");
        File.WriteAllText(bad, "nope");

        var results = RunBatch([bad, NoisePhoto("a.png", 900)], new(Get(DestinationKind.FormatResize), LimitBytes: 100_000));

        Assert.Equal(Outcome.Failed, results[0].Outcome);
        Assert.Equal(Outcome.Converted, results[1].Outcome);
        Assert.InRange(results[1].OutputBytes, 1, 100_000);
    }

    [Theory]
    [InlineData("example", DestinationKind.Everywhere, MetadataKinds.None, "example.jpg")]
    [InlineData("example", DestinationKind.Everywhere, MetadataKinds.All, "example_nometa.jpg")]
    [InlineData("example", DestinationKind.Social, MetadataKinds.None, "example_discord.jpg")]
    [InlineData("example", DestinationKind.Social, MetadataKinds.All, "example_discord_nometa.jpg")]
    [InlineData("example", DestinationKind.Social, MetadataKinds.Location, "example_discord_lessmeta.jpg")]
    [InlineData("example", DestinationKind.Email, MetadataKinds.None, "example_email.jpg")]
    [InlineData("example", DestinationKind.FormatResize, MetadataKinds.None, "example_converted.jpg")]
    [InlineData("example_discord", DestinationKind.Social, MetadataKinds.All, "example_discord_nometa.jpg")]
    [InlineData("example_discord_nometa", DestinationKind.Social, MetadataKinds.All, "example_discord_nometa.jpg")]
    public void Names_say_what_was_done(string name, DestinationKind kind, MetadataKinds remove, string expected)
    {
        var results = RunBatch([PhonePhoto(name + ".heic")], new(Get(kind), LimitBytes: 1_000_000, Remove: remove));
        Assert.Equal(expected, Path.GetFileName(results[0].OutputPath));
    }

    [Theory]
    [InlineData(NameStyle.Short, DestinationKind.Social, MetadataKinds.All, "example_di_nm.jpg")]
    [InlineData(NameStyle.Short, DestinationKind.Email, MetadataKinds.Camera, "example_em_lm.jpg")]
    [InlineData(NameStyle.Short, DestinationKind.FormatResize, MetadataKinds.None, "example_cv.jpg")]
    [InlineData(NameStyle.Original, DestinationKind.Social, MetadataKinds.All, "example.jpg")]
    public void Names_follow_the_chosen_style(NameStyle style, DestinationKind kind, MetadataKinds remove, string expected)
    {
        var options = new BatchOptions(Get(kind), LimitBytes: 1_000_000, Remove: remove, NameStyle: style);
        var input = PhonePhoto("example.heic");
        Assert.Equal(expected, Path.GetFileName(RunBatch([input], options)[0].OutputPath));

        // The same name again gets a number.
        Assert.Equal(expected.Replace(".jpg", " (2).jpg"), Path.GetFileName(RunBatch([input], options)[0].OutputPath));
    }

    [Theory]
    [InlineData(null, null, null, "example_converted.jpg", 480, 640)]
    [InlineData(200_000L, null, null, "example_converted.jpg", 480, 640)]
    [InlineData(null, 240u, null, "example_resized.jpg", 240, 320)]
    [InlineData(null, null, 320u, "example_resized.jpg", 240, 320)]
    [InlineData(null, 300u, 200u, "example_resized.jpg", 150, 200)]
    [InlineData(null, 5000u, 5000u, "example_converted.jpg", 480, 640)]
    public void Format_and_resize_can_be_used_alone_or_together(
        long? bytes, uint? width, uint? height, string expected, int newWidth, int newHeight)
    {
        PictureLimit? limit = (width ?? height) is null ? null : new(width, height);
        var options = new BatchOptions(Get(DestinationKind.FormatResize), bytes, MaxPicture: limit);
        var result = RunBatch([PhonePhoto("example.heic")], options)[0];

        Assert.Equal(expected, Path.GetFileName(result.OutputPath));
        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal(((uint)newWidth, (uint)newHeight), (output.Width, output.Height));
        Assert.Equal(newWidth == 480 ? null : "Made smaller to fit (480 × 640 before).", result.Message);
    }

    [Fact]
    public void Only_a_new_width_or_height_is_called_resized()
    {
        var resize = Get(DestinationKind.FormatResize);
        var everywhere = Get(DestinationKind.Everywhere);
        string Name(BatchOptions options, string path) => Path.GetFileName(RunBatch([path], options)[0].OutputPath)!;

        // Too small a limit for the pixels it has, so it shrinks.
        var noise = NoisePhoto("noise.png", 900);
        var result = RunBatch([noise], new(resize, LimitBytes: 50_000))[0];
        Assert.Equal("noise_resized.jpg", Path.GetFileName(result.OutputPath));
        var now = new MagickImageInfo(result.OutputPath!);
        Assert.Contains($"({now.Width} × {now.Height} now, 900 × 900 before)", result.Message);

        var phone = PhonePhoto("phone.heic");
        Assert.Equal("phone_rs_nm.jpg", Name(new(resize, MaxPicture: new(Width: 100), Remove: MetadataKinds.All, NameStyle: NameStyle.Short), phone));
        Assert.Equal("phone.jpg", Name(new(everywhere, Resolution: new(ShortSide: 5000)), phone));
        Assert.Equal("phone_resized.jpg", Name(new(everywhere, Resolution: new(ShortSide: 100)), phone));
        Assert.Equal("phone_compressed.jpg", Name(new(everywhere, Quality: PhotoQuality.Low), Renamed()));

        string Renamed()
        {
            using var image = new MagickImage(noise);
            return Save(image, "phone.jpeg", MagickFormat.Jpeg) is var path && Path.ChangeExtension(path, ".jpg") is var other && Copy(path, other) ? other : path;
        }

        static bool Copy(string from, string to)
        {
            File.Copy(from, to, overwrite: true);
            return true;
        }
    }

    [Fact]
    public void A_photo_stored_on_its_side_is_measured_the_way_it_looks()
    {
        using var image = new MagickImage(MagickColors.Teal, 640, 480) { Orientation = ImageMagick.Orientation.RightTop };
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        image.SetProfile(exif);
        var path = Save(image, "side.jpg", MagickFormat.Jpeg);
        var recipe = To(PhotoFormat.Jpeg);

        Assert.Equal(Outcome.AlreadyWorks, Convert(path, recipe with { MaxPicture = new(Width: 480) }).Outcome);
        Assert.Equal(Outcome.Converted, Convert(path, recipe with { MaxPicture = new(Height: 480) }).Outcome);
    }

    [Theory]
    [InlineData(SocialSiteKind.Telegram, 8000, 6000, 2560, 1920)]
    [InlineData(SocialSiteKind.Facebook, 8000, 6000, 2048, 1536)]
    [InlineData(SocialSiteKind.Instagram, 3024, 4032, 1440, 1920)]
    [InlineData(SocialSiteKind.Bluesky, 3024, 4032, 3000, 4000)]
    [InlineData(SocialSiteKind.TikTok, 3024, 4032, 1080, 1440)]
    [InlineData(SocialSiteKind.TikTok, 4032, 3024, 1440, 1080)]
    [InlineData(SocialSiteKind.TikTok, 1000, 4000, 480, 1920)]
    [InlineData(SocialSiteKind.Snapchat, 6048, 8064, 1080, 1440)]
    [InlineData(SocialSiteKind.LinkedIn, 8064, 6048, 6942, 5207)]
    [InlineData(SocialSiteKind.LinkedIn, 4032, 3024, 4032, 3024)]
    public void Pictures_fit_each_site_and_keep_their_shape(
        SocialSiteKind site, uint width, uint height, int newWidth, int newHeight)
    {
        var limit = On(site).MaxPicture ?? new();
        var fit = limit.Fit(width, height);
        Assert.Equal(((uint)newWidth, (uint)newHeight), fit);
        Assert.True(limit.Allows(fit.Width, fit.Height));
    }

    [Theory]
    [InlineData(PhotoFormat.Avif, ".avif")]
    [InlineData(PhotoFormat.Tiff, ".tif")]
    [InlineData(PhotoFormat.Bmp, ".bmp")]
    public void Newer_formats_can_be_saved_and_opened_again(PhotoFormat format, string extension)
    {
        var options = new BatchOptions(Get(DestinationKind.FormatResize), Format: format, Resolution: new(LongSide: 400));
        var result = RunBatch([PhonePhoto("photo.heic")], options)[0];
        Assert.Equal((Outcome.Converted, extension), (result.Outcome, Path.GetExtension(result.OutputPath)));
        var data = File.ReadAllBytes(result.OutputPath!);
        Assert.Equal(format, PhotoFormats.Detect(data, result.OutputPath!));
        using var image = new MagickImage(data);
        Assert.Equal(400u, Math.Max(image.Width, image.Height));

        // It opens again as a source.
        Assert.Equal(Outcome.Converted, Convert(result.OutputPath!, To(PhotoFormat.Jpeg)).Outcome);
    }

    [Fact]
    public void Discord_keeps_see_through_parts_and_converts_what_it_cant_show()
    {
        using var clear = new MagickImage(MagickColors.Transparent, 300, 200);
        clear.Draw(new Drawables().FillColor(MagickColors.Red).Rectangle(50, 50, 150, 150));
        using var solid = new MagickImage(MagickColors.Teal, 300, 200);
        string[] paths =
        [
            Save(clear, "logo.tiff", MagickFormat.Tiff), Save(solid, "scan.tiff", MagickFormat.Tiff),
            Save(solid, "old.bmp", MagickFormat.Bmp3), Save(solid, "new.avif", MagickFormat.Avif),
            Save(clear, "fine.webp", MagickFormat.WebP), Save(solid, "fine.png", MagickFormat.Png),
        ];
        var results = RunBatch(paths, new(On(SocialSiteKind.Discord)));
        Assert.Equal(
            ["logo_discord.png", "scan_discord.jpg", "old_discord.jpg", "new_discord.jpg", "fine.webp", "fine.png"],
            paths.Select((_, i) => Path.GetFileName(results[i].OutputPath)));
        using var output = new MagickImage(results[0].OutputPath!);
        Assert.Equal(0, output.GetPixels().GetPixel(0, 0).ToColor()!.A);
    }

    [Fact]
    public void Facebook_only_gets_small_pngs()
    {
        using var solid = new MagickImage(MagickColors.Teal, 300, 200);
        var results = RunBatch([Save(solid, "small.png", MagickFormat.Png), NoisePhoto("large.png", 900)], new(On(SocialSiteKind.Facebook)));
        Assert.Equal((Outcome.AlreadyWorks, Outcome.Converted), (results[0].Outcome, results[1].Outcome));
        Assert.EndsWith("large_facebook.jpg", results[1].OutputPath);
    }

    [Fact]
    public void Original_resolution_goes_past_the_best_size_but_not_past_the_limit()
    {
        var facebook = SocialSite.Get(SocialSiteKind.Facebook);
        Assert.Null(facebook.For(facebook.Choices[0], prefersBest: false).MaxPicture);
        var snapchat = SocialSite.Get(SocialSiteKind.Snapchat);
        Assert.Equal((4320u, 5760u), snapchat.For(snapchat.Choices[0], prefersBest: false).MaxPicture!.Fit(6048, 8064));
    }

    [Fact]
    public void Every_site_gives_a_file_that_fits_and_is_named_after_it()
    {
        Assert.Equal(Enum.GetValues<SocialSiteKind>(), SocialSite.All.Select(s => s.Kind));
        Assert.Equal(SocialSite.All.Count, SocialSite.All.Select(s => s.ShortEnding).Distinct().Count());
        var input = NoisePhoto("noise.png", 2400); // About 17 MB, so every limit but Discord's matters.
        foreach (var site in SocialSite.All)
        {
            var folder = Path.Combine(_folder, site.Kind.ToString());
            var place = On(site.Kind) with { AcceptedAsIs = new HashSet<PhotoFormat>() };
            var result = RunBatch([input], new(place, SaveFolder: folder))[0];
            Assert.Equal(Outcome.Converted, result.Outcome);
            Assert.Equal($"noise_{site.Kind.ToString().ToLowerInvariant()}.jpg", Path.GetFileName(result.OutputPath));
            Assert.True(result.OutputBytes <= (place.LimitBytes ?? long.MaxValue));
            using var output = new MagickImage(result.OutputPath!);
            Assert.True(place.MaxPicture?.Allows(output.Width, output.Height) ?? true);
        }
    }

    [Fact]
    public void Quality_choice_changes_the_size()
    {
        var input = NoisePhoto("noise.png", 400);
        long Size(PhotoQuality quality) =>
            Convert(input, To(PhotoFormat.Jpeg) with { Quality = quality }).OutputBytes;

        Assert.True(Size(PhotoQuality.Medium) < Size(PhotoQuality.High));
        Assert.True(Size(PhotoQuality.High) < Size(PhotoQuality.Highest));
    }

    [Fact]
    public void Too_long_a_name_suggests_shorter_endings()
    {
        var recipe = To(PhotoFormat.Jpeg) with { Endings = new NameEndings(new string('x', 250), "") };
        var result = Convert(PhonePhoto(), recipe);

        Assert.Equal(Outcome.Failed, result.Outcome);
        Assert.Contains("Settings", result.Message);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Cancelling_stops_the_run()
    {
        using var stop = new CancellationTokenSource();
        string[] paths = [PhonePhoto("1.heic"), PhonePhoto("2.heic")];

        Assert.ThrowsAny<OperationCanceledException>(() => BatchConverter.Run(
            paths, new(Get(DestinationKind.Everywhere)), _ => { }, (_, _) => stop.Cancel(), stop.Token));

        Assert.True(File.Exists(Path.Combine(_folder, "1.jpg")));
        Assert.False(File.Exists(Path.Combine(_folder, "2.jpg")));
    }
}
