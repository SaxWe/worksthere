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
        foreach (var name in (string[])["notes.mp4", "list.mp4", "song.mp4"])
            Assert.Equal("This isn't a video WorksThere can open.", Convert(At(name), new()).Message);
        Assert.Equal("This file is no longer there.", Convert(At("gone.mp4"), new()).Message);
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
}
