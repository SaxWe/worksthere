using ImageMagick;
using System.Diagnostics;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class VideoConverterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-video-test-").FullName;

    static VideoConverterTests()
    {
        // The app only uses the FFmpeg it comes with. Tests get theirs from the PC.
        VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private string Make(string name, string size = "640x360", double seconds = 2, bool sound = true, params string[] extra)
    {
        string[] arguments =
        [
            "-v", "error", "-f", "lavfi", "-i", FormattableString.Invariant($"testsrc2=s={size}:r=30:d={seconds}"),
            .. sound ? ["-f", "lavfi", "-i", FormattableString.Invariant($"sine=d={seconds}")] : Array.Empty<string>(),
            "-pix_fmt", "yuv420p", "-preset", "ultrafast", .. extra, At(name),
        ];
        Ffmpeg(arguments);
        return At(name);
    }

    private static void Ffmpeg(params string[] arguments)
    {
        var (worked, text) = VideoTool.Run(arguments, TestContext.Current.CancellationToken);
        Assert.True(worked, text);
    }

    private static ConversionResult Convert(string path, VideoRecipe recipe, Action<double>? progress = null) =>
        VideoConverter.Convert(path, recipe, progress, TestContext.Current.CancellationToken);

    private static VideoInfo Read(string path) => VideoTool.Read(path, TestContext.Current.CancellationToken)!;

    [Fact]
    public void Other_kinds_of_video_become_an_mp4_that_plays_anywhere()
    {
        var input = Make("trip é [1].mkv", extra: ["-c:v", "libvpx", "-c:a", "libopus"]);
        var before = File.ReadAllBytes(input);
        var steps = new List<double>();
        var result = Convert(input, new(), steps.Add);

        Assert.Equal((Outcome.Converted, At("trip é [1].mp4"), null), (result.Outcome, result.OutputPath, result.Message));
        var video = Read(result.OutputPath!);
        Assert.Equal(("h264", "yuv420p", "aac", 640u, 360u), (video.VideoCodec, video.PixelFormat, video.AudioCodec, video.Width, video.Height));
        Assert.InRange(video.Duration.TotalSeconds, 1.9, 2.2);
        Assert.Equal(before, File.ReadAllBytes(input));
        Assert.Equal(1, steps[^1], 1);
        Assert.Equal(2, Directory.GetFiles(_folder).Length); // Nothing temporary is left.
        Assert.Equal(Outcome.AlreadyWorks, Convert(result.OutputPath!, new()).Outcome);
    }

    [Fact]
    public void A_video_that_only_has_the_wrong_wrapper_is_copied_without_loss()
    {
        var input = Make("clip.mov", seconds: 1);
        var result = Convert(input, new());
        Ffmpeg("-i", input, "-map", "0:v", "-f", "framemd5", At("a.txt"));
        Ffmpeg("-i", result.OutputPath!, "-map", "0:v", "-f", "framemd5", At("b.txt"));
        static string[] Frames(string path) => [.. File.ReadLines(path).Where(l => !l.StartsWith('#')).Select(l => l.Split(',')[^1])];
        Assert.Equal(Frames(At("a.txt")), Frames(At("b.txt")));
    }

    [Theory]
    [InlineData(3_000_000)]
    [InlineData(600_000)]
    [InlineData(150_000)]
    public void Size_limits_are_kept_and_used_well(long max)
    {
        var input = Make("noisy.mkv", "1280x720", 6, extra: ["-vf", "noise=alls=40:allf=t"]);
        var result = Convert(input, new(MaxBytes: max));
        Assert.Equal(Outcome.Converted, result.Outcome);
        Assert.InRange(result.OutputBytes, max * 0.6, max);
        var video = Read(result.OutputPath!);
        Assert.InRange(video.Duration.TotalSeconds, 5.9, 6.2);
        Assert.Equal(1280 / 720.0, video.Width / (double)video.Height, 1);
        Assert.Equal(video.Width < 1280, result.Message is not null);
    }

    /// <summary>The middle color of each corner, clockwise from the top left.</summary>
    private static string[] Corners(MagickImage image)
    {
        using var pixels = image.GetPixels();
        int right = (int)image.Width * 7 / 8, left = (int)image.Width / 8, top = (int)image.Height / 8, bottom = (int)image.Height * 7 / 8;
        return [.. new[] { (left, top), (right, top), (right, bottom), (left, bottom) }.Select(p => pixels.GetPixel(p.Item1, p.Item2).ToColor()!)
            .Select(c => c.R > c.G && c.R > c.B ? "red" : c.G > c.B ? "green" : "blue")];
    }

    [Theory]
    [InlineData(Turn.Right, new[] { "blue", "red", "green", "blue" }, false)]
    [InlineData(Turn.Left, new[] { "green", "blue", "blue", "red" }, false)]
    [InlineData(Turn.UpsideDown, new[] { "blue", "blue", "red", "green" }, false)]
    [InlineData(Turn.Right, new[] { "blue", "red", "green", "blue" }, true)]
    public void Videos_and_photos_can_be_rotated(Turn turn, string[] corners, bool hasTag)
    {
        // Red and green on top, blue below.
        Ffmpeg("-f", "lavfi", "-i", "color=red:s=320x180:d=1", "-f", "lavfi", "-i", "color=green:s=320x180:d=1", "-f", "lavfi", "-i", "color=blue:s=640x180:d=1",
            "-filter_complex", "[0][1]hstack[t];[t][2]vstack", "-pix_fmt", "yuv420p", At("flags.mp4"));
        var input = At("flags.mp4");
        if (hasTag) // Stored on its side, with a note that puts it upright.
        {
            Ffmpeg("-i", input, "-vf", "transpose=cclock", At("side.mp4"));
            Ffmpeg("-display_rotation", "-90", "-i", At("side.mp4"), "-c", "copy", At("tagged.mp4"));
            input = At("tagged.mp4");
            Assert.Equal((640u, 360u), (Read(input).Width, Read(input).Height));
        }
        File.WriteAllBytes(At("flags.png"), FrameReader.Read(input, default, null, exactColors: true, cancel: TestContext.Current.CancellationToken)!);
        var size = turn == Turn.UpsideDown ? (640u, 360u) : (360u, 640u);
        var options = new BatchOptions(Destination.All.Single(d => d.Kind == DestinationKind.Everywhere));
        var results = new List<ConversionResult>();
        BatchConverter.Run([input, At("flags.png")], options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken, turns: [turn, turn]);

        Assert.All(results, r => Assert.Equal((Outcome.Converted, null), (r.Outcome, r.Message)));
        Assert.All(results, r => Assert.Contains("_rotated.", r.OutputPath));
        foreach (var picture in new[]
        {
            FrameReader.Read(results[0].OutputPath!, default, null, exactColors: true, cancel: TestContext.Current.CancellationToken)!,
            File.ReadAllBytes(results[1].OutputPath!),
            PreviewMaker.ToCrop(input, null, 640, turn, TestContext.Current.CancellationToken)!,
            PreviewMaker.Make(input, options, 1, ShapeFix.LeaveAsIs, null, null, turn, TestContext.Current.CancellationToken).Result!.After,
        })
        {
            using var image = new MagickImage(picture);
            Assert.Equal(size, (image.Width, image.Height));
            Assert.Equal(corners, Corners(image));
        }

        // The crop is a part of the turned picture.
        BatchConverter.Run([input], options with { Destination = options.Destination with { Shape = PictureShape.Exactly(1, 1) } }, _ => { }, (_, r) => results.Add(r),
            TestContext.Current.CancellationToken, fixes: [ShapeFix.Crop], turns: [turn]);
        Assert.Equal((360u, 360u), (Read(results[2].OutputPath!).Width, Read(results[2].OutputPath!).Height));
    }

    [Fact]
    public void Removing_sound_leaves_the_picture_exactly_as_it_was()
    {
        var clip = Make("clip.mp4");
        var silent = Make("silent.mp4", sound: false);
        var options = new BatchOptions(Destination.All.Single(d => d.Kind == DestinationKind.Everywhere), RemovesSound: true);
        var results = new List<ConversionResult>();
        BatchConverter.Run([clip, silent], options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
        Assert.Equal((Outcome.Converted, At("clip_nosound.mp4")), (results[0].Outcome, results[0].OutputPath));
        Assert.Equal(Outcome.AlreadyWorks, results[1].Outcome); // There was nothing to remove.
        Assert.Null(Read(At("clip_nosound.mp4")).AudioCodec);
        Ffmpeg("-i", clip, "-map", "0:v", "-f", "framemd5", At("a.txt"));
        Ffmpeg("-i", At("clip_nosound.mp4"), "-map", "0:v", "-f", "framemd5", At("b.txt"));
        static string[] Frames(string path) => [.. File.ReadLines(path).Where(l => !l.StartsWith('#')).Select(l => l.Split(',')[^1])];
        Assert.Equal(Frames(At("a.txt")), Frames(At("b.txt")));

        var estimate = FileSample.Take(clip, TestContext.Current.CancellationToken)!.EstimateFor(options)!;
        Assert.Equal((false, true), (estimate.Unchanged, estimate.KeepsPicture));
        Assert.InRange(results[0].OutputBytes, estimate.Bytes * 0.7, estimate.Bytes * 1.5);

        // Also with an email's choice to keep the format, and when the video has to be made again.
        foreach (var with in new[]
        {
            options with { Destination = Destination.All.Single(d => d.Kind == DestinationKind.Email), KeepsVideoFormat = true },
            options with { Quality = PhotoQuality.Low },
            options with { NameStyle = NameStyle.Original, Remove = MetadataKinds.All },
        })
        {
            BatchConverter.Run([clip], with, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
            Assert.Equal(Outcome.Converted, results[^1].Outcome);
            Assert.Null(Read(results[^1].OutputPath!).AudioCodec);
        }

        // One video can lose it while another keeps it.
        BatchConverter.Run([clip, Make("other.mkv")], options with { RemovesSound = false }, _ => { }, (_, r) => results.Add(r),
            TestContext.Current.CancellationToken, silences: [true, false]);
        Assert.Equal([null, "aac"], results[^2..].Select(r => Read(r.OutputPath!).AudioCodec));

        // A GIF never has any, so its name doesn't mention it.
        BatchConverter.Run([clip], options with { VideoFormat = VideoFormat.Gif }, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
        Assert.Equal("clip.gif", Path.GetFileName(results[^1].OutputPath));

        // An MP3 of the video is only its sound, so that stays.
        BatchConverter.Run([clip], options with { VideoFormat = VideoFormat.Mp3 }, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
        Assert.Equal((Outcome.Converted, ".mp3"), (results[^1].Outcome, Path.GetExtension(results[^1].OutputPath)));
    }

    [Fact]
    public void An_impossible_size_is_explained()
    {
        var result = Convert(Make("long.mkv", "320x240", 20), new(MaxBytes: 60_000));
        Assert.Equal(Outcome.Failed, result.Outcome);
        Assert.Contains("too long", result.Message);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Turned_videos_stay_upright_and_fit_a_picture_limit()
    {
        Make("flat.mp4", "1280x720", 1);
        Ffmpeg("-display_rotation", "90", "-i", At("flat.mp4"), "-c", "copy", At("turned.mov"));
        Assert.Equal((720u, 1280u), (Read(At("turned.mov")).Width, Read(At("turned.mov")).Height));

        var result = Convert(At("turned.mov"), new(MaxPicture: new(Width: 361)));
        var video = Read(result.OutputPath!);
        Assert.Equal((360u, 640u), (video.Width, video.Height));
        Assert.Equal("Made smaller to fit (720 × 1280 before).", result.Message);
    }

    [Fact]
    public void Hdr_becomes_normal_color()
    {
        var input = Make("hdr.mov", extra:
        [
            "-c:v", "libx265", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error",
            "-vf", "setparams=color_trc=arib-std-b67:color_primaries=bt2020:colorspace=bt2020nc",
        ]);
        Assert.True(Read(input).IsHdr);
        var video = Read(Convert(input, new()).OutputPath!);
        Assert.Equal(("h264", "yuv420p", false), (video.VideoCodec, video.PixelFormat, video.IsHdr));
    }

    [Theory]
    [InlineData(".mov", MetadataKinds.All)]
    [InlineData(".mov", MetadataKinds.Location)]
    [InlineData(".mkv", MetadataKinds.All)]
    [InlineData(".mov", MetadataKinds.DateTaken)]
    [InlineData(".mov", MetadataKinds.Camera | MetadataKinds.NamesAndNotes)]
    public void Hidden_details_go_when_asked(string extension, MetadataKinds remove)
    {
        var input = Make("tagged" + extension, seconds: 1, extra:
        [
            "-metadata", "title=Secret Title", "-metadata", "location=+40.7000-074.0000/",
            "-metadata", "com.apple.quicktime.make=SecretMaker", "-metadata", "creation_time=2021-02-03T04:05:06Z",
            "-movflags", "use_metadata_tags",
        ]);
        var output = Convert(input, new(Remove: remove)).OutputPath!;
        var bytes = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output));
        var tags = string.Join(" ", Read(output).Tags.Keys);
        Assert.Equal(remove.HasFlag(MetadataKinds.Location), !bytes.Contains("+40.7"));
        Assert.Equal(remove.HasFlag(MetadataKinds.NamesAndNotes), !bytes.Contains("Secret Title"));
        Assert.Equal(remove.HasFlag(MetadataKinds.Camera), !bytes.Contains("SecretMaker"));
        Assert.Equal(remove.HasFlag(MetadataKinds.DateTaken), !tags.Contains("creation_time") && !bytes.Contains("2021-02"));
    }

    [Fact]
    public void Gifs_fit_the_limit_and_move()
    {
        var input = Make("clip.mkv", "1280x720", 3);
        var large = Convert(input, new(VideoFormat.Gif));
        Assert.Equal(".gif", Path.GetExtension(large.OutputPath));
        var video = Read(large.OutputPath!);
        Assert.Equal(("gif", 640u, 360u, 25.0), (video.VideoCodec, video.Width, video.Height, video.FramesPerSecond));

        var small = Convert(input, new(VideoFormat.Gif, MaxBytes: large.OutputBytes / 3));
        Assert.InRange(small.OutputBytes, 1, large.OutputBytes / 3);
        Assert.InRange(Read(small.OutputPath!).Duration.TotalSeconds, 2.8, 3.2);
    }

    [Theory]
    [InlineData(PhotoQuality.Low, VideoFormat.Mp4)]
    [InlineData(PhotoQuality.High, VideoFormat.Mp4)]
    [InlineData(PhotoQuality.Highest, VideoFormat.Mp4)]
    [InlineData(PhotoQuality.High, VideoFormat.Gif)]
    public void Estimates_are_close(PhotoQuality quality, VideoFormat format)
    {
        var input = Make("clip.mkv", "854x480", 6);
        var options = new BatchOptions(
            Destination.All.Single(d => d.Kind == DestinationKind.FormatResize), Quality: quality, VideoFormat: format);
        var sample = FileSample.Take(input, TestContext.Current.CancellationToken)!;
        Assert.Null(sample.EstimateFor(options));
        sample.Measure(options, TestContext.Current.CancellationToken);
        var estimate = sample.EstimateFor(options)!;
        ConversionResult? result = null;
        BatchConverter.Run([input], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);
        Assert.InRange(estimate.Bytes / (double)result!.OutputBytes, 0.5, 2);
        Assert.False(estimate.Unchanged);
        if (format == VideoFormat.Mp4)
            Assert.True(FileSample.Take(result.OutputPath!, TestContext.Current.CancellationToken)!.EstimateFor(options with { Quality = PhotoQuality.High })!.Unchanged);
        Assert.Equal(100_000, sample.EstimateFor(options with { LimitBytes = 100_000 })!.Bytes);
    }

    [Fact]
    public void Pictures_can_be_taken_out_of_a_video()
    {
        // Black for two seconds, then white. The pixels are twice as wide as they are tall.
        var clip = At("clip.mp4");
        Ffmpeg("-f", "lavfi", "-i", "color=black:s=320x240:d=2", "-f", "lavfi", "-i", "color=white:s=320x240:d=2",
            "-filter_complex", "[0][1]concat,setsar=2", "-pix_fmt", "yuv420p", clip);
        (uint, uint, bool) Look(double seconds, uint? width, bool quick)
        {
            using var image = new MagickImage(FrameReader.Read(
                clip, TimeSpan.FromSeconds(seconds), width, quick, cancel: TestContext.Current.CancellationToken)!);
            using var pixels = image.GetPixels();
            return (image.Width, image.Height, pixels.GetPixel(5, 5).ToColor()!.R > 128);
        }
        Assert.Equal((640u, 240u, false), Look(1.9, null, false));
        Assert.Equal((640u, 240u, true), Look(2.1, null, false));
        Assert.Equal((160u, 60u, false), Look(0, 160, true));
        Assert.Null(FrameReader.Read(clip, TimeSpan.FromSeconds(60), 160, cancel: TestContext.Current.CancellationToken));
        Assert.Null(FrameReader.Read(At("missing.mp4"), default, 160, cancel: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(ShapeFix.Crop, 270u)]
    [InlineData(ShapeFix.AddBorders, 480u)]
    public void A_video_can_get_another_shape(ShapeFix fix, uint width)
    {
        // Red on the left and right, green in the middle.
        var clip = At("clip.mp4");
        Ffmpeg("-f", "lavfi", "-i", "color=red:s=640x480:d=1", "-vf", "drawbox=x=160:w=320:h=480:color=lime:t=fill", "-pix_fmt", "yuv420p", clip);
        var tall = new VideoRecipe(Shape: PictureShape.Exactly(9, 16), Fix: fix, Border: BorderColor.Black, MaxPicture: new(ShortSide: 480));
        var result = Convert(clip, tall);
        var video = Read(result.OutputPath!);
        Assert.Equal((width, fix == ShapeFix.Crop ? 480u : 852u), (video.Width, video.Height));
        using var image = new MagickImage(FrameReader.Read(result.OutputPath!, default, null, exactColors: true, cancel: TestContext.Current.CancellationToken)!);
        using var pixels = image.GetPixels();
        var (top, left) = (pixels.GetPixel((int)width / 2, 10).ToColor()!, pixels.GetPixel(4, (int)video.Height / 2).ToColor()!);
        if (fix == ShapeFix.Crop)
            Assert.True(top.G > 200 && left.G > 200); // The red sides are gone.
        else
            Assert.True(top.G < 20 && left.R > 200); // All of it is there, with black above.

        if (fix == ShapeFix.Crop)
        {
            // Half as large, in the top right corner, which is red.
            var corner = Convert(clip, tall with { Crop = new(1, 0, 0.5) });
            Assert.Equal((134u, 240u), (Read(corner.OutputPath!).Width, Read(corner.OutputPath!).Height));
            using var part = new MagickImage(FrameReader.Read(corner.OutputPath!, default, null, exactColors: true, cancel: TestContext.Current.CancellationToken)!);
            using var red = part.GetPixels();
            Assert.True(red.GetPixel(4, 100).ToColor()!.R > 200);
        }

        var gif = Convert(clip, tall with { Format = VideoFormat.Gif, Shape = PictureShape.Exactly(1, 1) });
        Assert.Equal((480u, 480u), (Read(gif.OutputPath!).Width, Read(gif.OutputPath!).Height));
        Assert.Equal(Outcome.AlreadyWorks, Convert(clip, tall with { Shape = new(3 / 4.0, 2) }).Outcome); // It fits.
        Assert.Equal(Outcome.AlreadyWorks, Convert(clip, tall with { Shape = new(0.5, 1, PhotosOnly: true) }).Outcome);
    }

    [Fact]
    public void A_smaller_copy_is_only_kept_if_it_is_smaller()
    {
        var clip = At("clip.mp4");
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=320x240:d=1", "-pix_fmt", "yuv420p", "-crf", "40", clip);
        var kept = Convert(clip, new(Quality: PhotoQuality.Medium, Compresses: true));
        Assert.Equal((Outcome.AlreadyWorks, clip), (kept.Outcome, kept.OutputPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(clip)!));

        // Still needs a copy without its details, so that one keeps the video as it is.
        var cleaned = Convert(clip, new(Quality: PhotoQuality.Medium, Compresses: true, Remove: MetadataKinds.All));
        Assert.Equal(Outcome.Converted, cleaned.Outcome);
        Assert.InRange(cleaned.OutputBytes, 1, new FileInfo(clip).Length + 1000);
    }

    [Fact]
    public void A_size_limit_that_lowers_the_chosen_resolution_is_mentioned()
    {
        var clip = Make("clip.mkv", "1920x1080", 4, extra: ["-vf", "noise=alls=40:allf=t"]);
        var result = Convert(clip, new(MaxBytes: 400_000, MaxPicture: new(ShortSide: 720)));
        Assert.Matches(@"^Made smaller to fit the size limit \(\d+ × \d+ now, 1920 × 1080 before\)\.$", result.Message);
    }

    [Theory]
    [InlineData(VideoFormat.Mp4)]
    [InlineData(VideoFormat.Gif)]
    public void A_video_preview_compares_the_same_moment(VideoFormat format)
    {
        var clip = Make("clip.mkv", "854x480", 6);
        var options = new BatchOptions(
            Destination.All.Single(d => d.Kind == DestinationKind.FormatResize), LimitBytes: 900_000, VideoFormat: format, MaxPicture: new(LongSide: 400));
        var (result, problem) = PreviewMaker.Make(
            clip, options, 1, ShapeFix.LeaveAsIs, new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)), cancel: TestContext.Current.CancellationToken);
        Assert.Null(problem);
        Assert.InRange(result!.Bytes!.Value, 1, 900_000);
        using var before = new MagickImage(result.Before);
        using var after = new MagickImage(result.After);
        Assert.Equal(854u, before.Width);
        Assert.InRange(after.Width, 200u, 400u); // A GIF shrinks further to fit the limit.
        using var later = new MagickImage(FrameReader.Read(
            clip, TimeSpan.FromSeconds(3.2), null, exactColors: true, cancel: TestContext.Current.CancellationToken)!);
        double Difference(MagickImage other)
        {
            other.Resize(new MagickGeometry(after.Width, after.Height) { IgnoreAspectRatio = true });
            return other.Compare(after, ErrorMetric.RootMeanSquared);
        }
        Assert.InRange(Difference(before), 0, Difference(later) * 0.8);
        Assert.Equal([clip], Directory.GetFiles(Path.GetDirectoryName(clip)!)); // Nothing is saved.
    }

    [Fact]
    public void An_email_with_a_video_and_a_photo_stays_under_its_limit()
    {
        var video = Make("clip.mkv", "1280x720", 5, extra: ["-vf", "noise=alls=40:allf=t"]);
        var photo = At("photo.heic");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", "sideways.heic"), photo);
        var options = new BatchOptions(Destination.All.Single(d => d.Kind == DestinationKind.Email), LimitBytes: 900_000);
        var results = new List<ConversionResult>();
        BatchConverter.Run([video, photo], options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
        Assert.All(results, r => Assert.Equal(Outcome.Converted, r.Outcome));
        Assert.InRange(results.Sum(r => r.OutputBytes), 500_000, 900_000);
    }

    [Fact]
    public void Email_videos_can_keep_their_format()
    {
        var options = new BatchOptions(Destination.All.Single(d => d.Kind == DestinationKind.Email), KeepsVideoFormat: true);
        ConversionResult Run(string path, BatchOptions with)
        {
            ConversionResult? result = null;
            BatchConverter.Run([path], with, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);
            return result!;
        }
        var phone = Make("phone.mov", extra: ["-c:v", "libx265", "-tag:v", "hvc1", "-x265-params", "log-level=error"]);
        string[] paths = [phone, Make("old.avi", extra: ["-c:v", "mpeg4"]), Make("web.webm", extra: ["-c:v", "libvpx", "-c:a", "libopus"]), Make("clip.mp4")];
        foreach (var path in paths)
        {
            var result = Run(path, options);
            Assert.Equal((Outcome.AlreadyWorks, path), (result.Outcome, result.OutputPath));
            Assert.True(FileSample.Take(path, TestContext.Current.CancellationToken)!.EstimateFor(options)!.Unchanged);
        }

        // Taking out hidden details doesn't touch the picture.
        var clean = Run(phone, options with { Remove = MetadataKinds.All });
        Assert.Equal((Outcome.Converted, ".mov", "hevc"), (clean.Outcome, Path.GetExtension(clean.OutputPath), Read(clean.OutputPath!).VideoCodec));

        // Too large for the limit. An AVI can't be saved, so it becomes an MP4.
        foreach (var (path, ending) in new[] { (phone, ".mov"), (paths[1], ".mp4"), (paths[2], ".webm") })
        {
            var limit = new FileInfo(path).Length * 2 / 3;
            var small = Run(path, options with { LimitBytes = limit });
            Assert.Equal((Outcome.Converted, ending), (small.Outcome, Path.GetExtension(small.OutputPath)));
            Assert.InRange(small.OutputBytes, 1, limit);
        }

        // Without the choice they become MP4, as before.
        Assert.Equal(".mp4", Path.GetExtension(Run(phone, options with { KeepsVideoFormat = false }).OutputPath));
    }

    [Fact]
    public void A_zip_stays_under_the_email_limit()
    {
        string[] videos = [Make("a.mkv", "1280x720", 4, extra: ["-vf", "noise=alls=40:allf=t"]), Make("b.mkv", "1280x720", 3)];
        var options = new BatchOptions(Destination.All.Single(d => d.Kind == DestinationKind.Email), LimitBytes: 700_000, Zip: true);
        var zip = BatchConverter.Run(videos, options, _ => { }, (_, _) => { }, TestContext.Current.CancellationToken)!;
        Assert.Equal("a_email and 1 more.zip", Path.GetFileName(zip.OutputPath));
        Assert.InRange(new FileInfo(zip.OutputPath!).Length, 400_000, 700_000);
        Assert.Equal(3, Directory.GetFiles(_folder).Length);
    }

    [Theory]
    [InlineData(VideoFormat.Mp4, null)]
    [InlineData(VideoFormat.Mp4, 60_000L)]
    [InlineData(VideoFormat.Gif, null)]
    [InlineData(VideoFormat.Mp3, null)]
    public void Trimming_keeps_only_the_chosen_part(VideoFormat format, long? max)
    {
        // Black for 2 seconds, then white.
        Ffmpeg("-f", "lavfi", "-i", "color=black:s=320x180:d=2[a];color=white:s=320x180:d=3[b];[a][b]concat", "-f", "lavfi", "-i", "sine=d=5",
            "-pix_fmt", "yuv420p", At("clip.mp4"));
        var result = Convert(At("clip.mp4"), new(format, max, Trim: new(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(4))));
        Assert.Equal(Outcome.Converted, result.Outcome);
        if (format == VideoFormat.Mp3)
        {
            Assert.Equal(".mp3", Path.GetExtension(result.OutputPath));
            Assert.InRange(result.OutputBytes, 192_000 / 8 * 1.4, 192_000 / 8 * 1.7);
            return;
        }
        Assert.InRange(Read(result.OutputPath!).Duration.TotalSeconds, 1.4, 1.6);
        Ffmpeg("-i", result.OutputPath!, "-frames:v", "1", At("first.png"));
        using var first = new ImageMagick.MagickImage(At("first.png"));
        Assert.True(first.GetPixels().GetPixel(10, 10).ToColor()!.R > 240);
    }

    [Fact]
    public void Impossible_trims_and_missing_sound_are_explained()
    {
        var input = Make("silent.mp4", "320x240", 2, sound: false);
        Assert.Contains("trim", Convert(input, new(Trim: new(TimeSpan.FromSeconds(3)))).Message);
        Assert.Equal("This video has no sound.", Convert(input, new(VideoFormat.Mp3)).Message);
        Assert.Equal(Outcome.AlreadyWorks, Convert(input, new(Trim: new(End: TimeSpan.FromSeconds(9)))).Outcome);
    }

    [Fact]
    public void Mp3_keeps_or_loses_its_tags_and_fits_a_limit()
    {
        var input = Make("song.mkv", "320x240", 4, extra: ["-metadata", "title=Secret Title"]);
        string Text(ConversionResult r) => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(r.OutputPath!)).Replace("\0", "");
        Assert.Contains("Secret Title", Text(Convert(input, new(VideoFormat.Mp3))));
        Assert.DoesNotContain("Secret Title", Text(Convert(input, new(VideoFormat.Mp3, Remove: MetadataKinds.All))));
        Assert.InRange(Convert(input, new(VideoFormat.Mp3, 40_000)).OutputBytes, 20_000, 40_000);
    }

    [Fact]
    public void Too_long_videos_are_converted_with_a_note()
    {
        var options = new BatchOptions(SocialSite.Get(SocialSiteKind.Bluesky).For(SocialSite.Get(SocialSiteKind.Bluesky).Choices[0]));
        var input = Make("long.mkv", "160x120", 1, sound: false, "-vf", "setpts=700*PTS", "-r", "1", "-t", "601");
        ConversionResult? result = null;
        BatchConverter.Run([input], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);
        Assert.Equal("It's longer than the 10 minutes allowed there.", result!.Message);
    }

    [Fact]
    public void Telegram_stickers_follow_its_rules()
    {
        var telegram = SocialSite.Get(SocialSiteKind.Telegram);
        var options = new BatchOptions(telegram.For(telegram.Choices.Single(c => c.IsSticker)));
        var video = Make("clip.mkv", "1280x720", 5, extra: ["-vf", "noise=alls=30:allf=t"]);
        var photo = At("small.png");
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Transparent, 200, 100))
        {
            image.GetPixels().SetPixel(100, 50, [255, 0, 0, 255]);
            image.Write(photo);
        }
        var results = new List<ConversionResult>();
        BatchConverter.Run([video, photo], options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);

        Assert.Equal(("clip_sticker.webm", "small_sticker.webp"), (Path.GetFileName(results[0].OutputPath), Path.GetFileName(results[1].OutputPath)));
        Assert.InRange(results[0].OutputBytes, 1, 256_000);
        Assert.Contains("first 3 seconds", results[0].Message);
        var sticker = Read(results[0].OutputPath!);
        Assert.Equal(("vp9", 512u, 288u, null), (sticker.VideoCodec, sticker.Width, sticker.Height, sticker.AudioCodec));
        Assert.InRange(sticker.Duration.TotalSeconds, 2.5, 3.0);
        using var output = new ImageMagick.MagickImage(results[1].OutputPath!);
        Assert.Equal((512u, 256u, true), (output.Width, output.Height, output.HasAlpha));
        Assert.Equal(0, output.GetPixels().GetPixel(0, 0).ToColor()!.A);
    }

    [Fact]
    public void Files_that_arent_videos_are_refused()
    {
        File.WriteAllText(At("notes.mp4"), "not a video");
        Make("other.mp4", seconds: 1);
        File.WriteAllText(At("list.mp4"), $"#EXTM3U\n#EXTINF:1,\n{At("other.mp4")}\n");
        Ffmpeg("-f", "lavfi", "-i", "sine=d=1", At("song.m4a"));
        File.Move(At("song.m4a"), At("song.mp4"));
        foreach (var name in (string[])["notes.mp4", "list.mp4"])
            Assert.Equal("This isn't a video WorksThere can open.", Convert(At(name), new()).Message);
        Assert.Equal("This file has sound but no picture.", Convert(At("song.mp4"), new()).Message);
        Assert.Equal("This file is no longer there.", Convert(At("gone.mp4"), new()).Message);
    }

    [Fact]
    public void Incomplete_copies_are_explained_with_details_to_send()
    {
        var whole = File.ReadAllBytes(Make("whole.mov", seconds: 1, extra: ["-metadata", "location=+40.7-074.0/"]));
        File.WriteAllBytes(At("My Trip.MOV"), whole[..(whole.Length / 2)]);
        File.WriteAllBytes(At("empty.mov"), []);
        File.WriteAllBytes(At("blank.mov"), new byte[5000]);

        var cut = Convert(At("My Trip.MOV"), new());
        Assert.StartsWith("Part of this video is missing", cut.Message);
        Assert.Contains($".MOV, {whole.Length / 2} bytes", cut.Details);
        Assert.Contains("bytes missing", cut.Details);
        Assert.Contains("moov atom not found", cut.Details);
        Assert.StartsWith("This file is empty", Convert(At("empty.mov"), new()).Message);
        Assert.StartsWith("This file has a size but no content", Convert(At("blank.mov"), new()).Message);

        // Nothing private goes along.
        var (_, text, code) = VideoTool.Inspect(At("whole.mov"), TestContext.Current.CancellationToken);
        Assert.Contains("+40.7", text);
        foreach (var details in (string[])[cut.Details!, VideoProblem.Details(At("whole.mov"), text, code)])
        {
            Assert.DoesNotContain("My Trip", details);
            Assert.DoesNotContain("whole", details);
            Assert.DoesNotContain(_folder, details);
            Assert.DoesNotContain("40.7", details);
        }
    }

    /// <summary>iPhones add a second sound that FFmpeg can't play. It isn't always the last one.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void An_iphone_video_with_spatial_sound_keeps_the_sound_that_plays(int unknown)
    {
        var input = Make("IMG.MOV", seconds: 2, extra:
        [
            "-map", "0:v", "-map", "1:a", "-map", "1:a", "-ac", "2", "-c:v", "libx265", "-x265-params", "log-level=error",
            "-pix_fmt", "yuv420p10le", "-tag:v", "hvc1", "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc",
        ]);
        var data = File.ReadAllBytes(input);
        var entries = new List<int>();
        for (var at = 0; data.AsSpan(at).IndexOf("mp4a"u8) is >= 0 and var next; at += next + 4)
            if (data.AsSpan(at + next - 8, 8) is [0, 0, 0, 1, 0, 0, ..]) // The others are inside these.
                entries.Add(at + next);
        Assert.Equal(2, entries.Count);
        var entry = data.AsSpan(entries[unknown]);
        "apac"u8.CopyTo(entry);
        "skip"u8.CopyTo(entry[entry.IndexOf("esds"u8)..]);
        if (entry.IndexOf("mp4a"u8) is >= 0 and < 100 and var inner)
            "apac"u8.CopyTo(entry[inner..]);
        File.WriteAllBytes(input, data);

        var video = Read(input);
        Assert.Equal(("aac", 2 - unknown), (video.AudioCodec, video.AudioStream));
        foreach (var format in (VideoFormat[])[VideoFormat.Mp4, VideoFormat.Mp3])
        {
            var result = Convert(input, new(format));
            Assert.True(result.Outcome == Outcome.Converted, result.Message + result.Details);
            if (format == VideoFormat.Mp4)
                Assert.Equal(("h264", "aac", false), (Read(result.OutputPath!).VideoCodec, Read(result.OutputPath!).AudioCodec, Read(result.OutputPath!).IsHdr));
        }
    }

    /// <summary>Like iPhones do, with a track that says something about the picture. FFmpeg 9 lists those as a group.</summary>
    [Fact]
    public void Videos_with_tracks_that_belong_together_open()
    {
        var input = Make("IMG.MOV", extra: ["-timecode", "00:00:00:00"]);
        Assert.Equal(("h264", "aac", 640u), (Read(input).VideoCodec, Read(input).AudioCodec, Read(input).Width));
        Assert.Equal(Outcome.Converted, Convert(input, new()).Outcome);

        // How FFmpeg 9 lists an iPhone video, with made-up numbers.
        var video = VideoTool.Parse("""
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'file:IMG.MOV':
              Metadata:
                major_brand     : qt  
              Duration: 00:00:10.00, start: 0.000000, bitrate: 10250 kb/s
              Stream group #0:0[0x3]: Track Reference:
                Stream #0:2[0x3](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709, progressive), 3840x2160, 10000 kb/s, 29.99 fps, 30 tbr, 600 tbn (default)
                  Side data:
                    Display Matrix: rotation of -90.00 degrees
                Stream #0:3[0x4](und): Data: none (mebx / 0x7862656D), 0 kb/s (default)
              Stream group #0:1[0x2]: Track Reference:
                Stream #0:1[0x2](und): Audio: apple_apac (apac / 0x63617061), 48000 Hz, 4.0, 384 kb/s
                Stream #0:4[0x5](und): Data: none (mebx / 0x7862656D), 0 kb/s (default)
              Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 160 kb/s (default)
            """)!;
        Assert.Equal((2160u, 3840u, 29.99), (video.Width, video.Height, video.FramesPerSecond));
        Assert.Equal(("aac", 0, 48_000), (video.AudioCodec, video.AudioStream, video.SampleRate));
    }

    [Fact]
    public void A_sites_best_shape_is_only_used_when_asked()
    {
        var input = Make("wide.mp4", seconds: 1);
        foreach (var (kind, width) in new[] { (SocialSiteKind.Instagram, 202u), (SocialSiteKind.Reddit, 288u) })
        {
            var place = SocialSite.Get(kind).For(SocialSite.Get(kind).Choices[0]);
            foreach (var fix in (ShapeFix[])[ShapeFix.LeaveAsIs, ShapeFix.Crop])
            {
                ConversionResult? result = null;
                BatchConverter.Run([input], new(place), _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken, fixes: [fix]);
                Assert.Equal(fix == ShapeFix.Crop ? width : 640, Read(result!.OutputPath!).Width);
            }
        }
    }

    [Theory]
    [InlineData(VideoFormat.Mp4, VideoEncoding.H265, "hevc", "aac")]
    [InlineData(VideoFormat.Mp4, VideoEncoding.Av1, "av1", "aac")]
    [InlineData(VideoFormat.Mov, VideoEncoding.H265, "hevc", "aac")]
    [InlineData(VideoFormat.Mov, VideoEncoding.Av1, "h264", "aac")] // Not possible there, so the usual one.
    [InlineData(VideoFormat.Mkv, null, "h264", "aac")]
    [InlineData(VideoFormat.WebM, null, "vp9", "opus")]
    [InlineData(VideoFormat.WebM, VideoEncoding.Av1, "av1", "opus")]
    public void Videos_can_be_saved_in_other_formats_and_encodings(
        VideoFormat format, VideoEncoding? encoding, string videoCodec, string audioCodec)
    {
        var input = Make("clip.avi", "320x240", extra: ["-c:v", "mpeg4"]);
        var recipe = new VideoRecipe(format, Encoding: encoding);
        var result = Convert(input, recipe);
        Assert.Equal((Outcome.Converted, VideoFormats.ExtensionFor(format)), (result.Outcome, Path.GetExtension(result.OutputPath)));
        var video = Read(result.OutputPath!);
        Assert.Equal((videoCodec, audioCodec, 320u), (video.VideoCodec, video.AudioCodec, video.Width));
        Assert.InRange(video.Duration.TotalSeconds, 1.9, 2.2);
        Assert.Equal(Outcome.AlreadyWorks, Convert(result.OutputPath!, recipe).Outcome);

        var small = Convert(input, recipe with { MaxBytes = 60_000 });
        Assert.True(small.Outcome == Outcome.Converted, small.Message);
        Assert.InRange(small.OutputBytes, 1, 60_000);
    }

    [Theory]
    [InlineData(VideoFormat.M4a, "aac")]
    [InlineData(VideoFormat.Wav, null)]
    [InlineData(VideoFormat.Flac, null)]
    public void The_sound_can_be_saved_alone(VideoFormat format, string? codec)
    {
        var input = Make("clip.mp4");
        var result = Convert(input, new(format));
        Assert.Equal((Outcome.Converted, VideoFormats.ExtensionFor(format)), (result.Outcome, Path.GetExtension(result.OutputPath)));
        Ffmpeg("-v", "error", "-xerror", "-i", result.OutputPath!, "-f", "null", "-");
        if (codec is null)
            Assert.StartsWith("WAV and FLAC", Convert(input, new(format, 10_000)).Message);
        else
            Assert.InRange(Convert(input, new(format, 20_000)).OutputBytes, 1, 20_000);
    }

    [Fact]
    public void Frame_rate_and_bitrate_can_be_chosen()
    {
        var input = Make("fast.mp4", "1280x720", 3, extra: ["-r", "60", "-vf", "noise=alls=30:allf=t"]);
        Assert.Equal(60, Read(input).FramesPerSecond, 1);
        Assert.Equal(Outcome.AlreadyWorks, Convert(input, new(MaxFrameRate: 60)).Outcome);
        var slow = Convert(input, new(MaxFrameRate: 30, VideoRate: 1_000_000));
        Assert.Equal(30, Read(slow.OutputPath!).FramesPerSecond, 1);
        Assert.InRange(slow.OutputBytes, 250_000, 600_000); // About 1 Mbps and the sound for three seconds.
    }

    [Fact]
    public void Gifs_stay_gifs_where_they_play_and_become_videos_elsewhere()
    {
        Ffmpeg("-f", "lavfi", "-i", "testsrc2=s=321x201:r=10:d=2", At("fun.gif"));
        ConversionResult? result = null;
        void Run(Destination place) =>
            BatchConverter.Run([At("fun.gif")], new(place), _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);

        var discord = SocialSite.Get(SocialSiteKind.Discord);
        Run(discord.For(discord.Choices[0]));
        Assert.Equal((Outcome.AlreadyWorks, At("fun.gif")), (result!.Outcome, result.OutputPath));
        var instagram = SocialSite.Get(SocialSiteKind.Instagram);
        Run(instagram.For(instagram.Choices[0]));
        Assert.Equal((Outcome.Converted, At("fun_instagram.mp4")), (result.Outcome, result.OutputPath));
        Assert.Equal("h264", Read(result.OutputPath!).VideoCodec);
    }

    [Fact]
    public void Sites_get_the_frame_rate_and_length_they_take()
    {
        var input = Make("fast.mp4", "320x240", 1, extra: ["-r", "60"]);
        var results = new List<ConversionResult>();
        foreach (var kind in (SocialSiteKind[])[SocialSiteKind.Facebook, SocialSiteKind.Bluesky])
            BatchConverter.Run([input], new(SocialSite.Get(kind).For(SocialSite.Get(kind).Choices[0])), _ => { }, (_, r) => results.Add(r),
                TestContext.Current.CancellationToken);
        Assert.Equal(Outcome.AlreadyWorks, results[0].Outcome);
        Assert.Equal(30, Read(results[1].OutputPath!).FramesPerSecond, 1);

        var x = SocialSite.Get(SocialSiteKind.X);
        Assert.Equal([140.0, 14_400.0], x.Choices.Select(c => x.For(c).Video!.MaxLength!.Value.TotalSeconds));
    }

    [Theory]
    [InlineData("1280x720", Outcome.AlreadyWorks)]
    [InlineData("1920x1080", Outcome.Converted)] // Gets smaller, but is still held to the limit for videos.
    public void The_photo_limit_of_a_site_does_not_shrink_its_videos(string size, Outcome outcome)
    {
        var x = SocialSite.Get(SocialSiteKind.X);
        var input = Make("large.mp4", size, seconds: 4, extra: ["-vf", "noise=alls=60:allf=t", "-b:v", "30M"]);
        Assert.True(new FileInfo(input).Length > 2 * x.Choices[0].LimitBytes);
        ConversionResult? result = null;
        BatchConverter.Run([input], new(x.For(x.Choices[0])), _ => { }, (_, r) => result = r, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(outcome, result!.Outcome);
        Assert.True(result.OutputBytes > x.Choices[0].LimitBytes, $"{result.OutputBytes} bytes");
    }

    [Fact]
    public void Stopping_leaves_nothing_behind()
    {
        var input = Make("long.mkv", "1280x720", 10);
        using var stop = new CancellationTokenSource();
        var time = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            VideoConverter.Convert(input, new(Quality: PhotoQuality.Highest), _ => stop.Cancel(), stop.Token));
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(8));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_new_encoding_does_not_make_a_small_file_large()
    {
        // Moving noise, squeezed hard. Keeping every mark that left would take far more space than the original.
        var input = Make("small.mp4", "640x360", 3, true, "-vf", "noise=alls=40:allf=t", "-c:v", "libx264", "-crf", "38", "-pix_fmt", "yuv420p");
        var length = new FileInfo(input).Length;
        VideoRecipe To(PhotoQuality quality) => new(VideoFormat.Mp4, null, null, MetadataKinds.None, Quality: quality, Encoding: VideoEncoding.H265, SaveFolder: At(quality.ToString()));

        var high = Convert(input, To(PhotoQuality.High));
        Assert.True(high.Outcome == Outcome.Converted, high.Message);
        Assert.InRange(high.OutputBytes, length * 0.6, length * 1.1);
        Assert.Null(high.Message);
        Assert.Equal((640u, 360u), (Read(high.OutputPath!).Width, Read(high.OutputPath!).Height));

        var highest = Convert(input, To(PhotoQuality.Highest));
        Assert.True(highest.OutputBytes > length * 1.1);
        Assert.StartsWith("That's larger than the original", highest.Message);
    }
}
