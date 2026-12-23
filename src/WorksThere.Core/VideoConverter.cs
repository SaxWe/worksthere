using System.ComponentModel;
using System.Globalization;

namespace WorksThere.Core;

/// <summary>What one video conversion should produce. The parts match <see cref="PhotoRecipe"/>.</summary>
public sealed record VideoRecipe(
    VideoFormat Format = VideoFormat.Mp4,
    long? MaxBytes = null,
    PictureLimit? MaxPicture = null,
    MetadataKinds Remove = MetadataKinds.None,
    TimeSpan? MaxLength = null,
    PhotoQuality Quality = PhotoQuality.High,
    NameEndings? Endings = null,
    string? SaveFolder = null,
    string? FallbackFolder = null,
    Trim? Trim = null,
    PictureShape? Shape = null,
    ShapeFix Fix = ShapeFix.LeaveAsIs,
    BorderColor Border = BorderColor.White,
    bool Compresses = false,
    CropPlace? Crop = null);

/// <summary>
/// Converts one video at a time to an MP4 that plays nearly everywhere (H.264 and AAC), a GIF, a sticker or an MP3.
/// Never changes the original and never uses the network.
/// </summary>
public static class VideoConverter
{
    private const double SmallestVideoRate = 60_000; // Bits per second. Below this there is little left to see.
    private const double BitsPerPixel = 0.05; // Below this H.264 looks blocky, so a smaller picture looks better.
    private const double StickerSeconds = 3;
    private const uint StickerSide = 512;
    private const uint SmallestSide = 240;
    internal static readonly PictureLimit GifSize = new(LongSide: 640);
    private const double FastestGif = 25;

    /// <param name="progress">Gets a share from 0 to 1. It can start again when a second try is needed.</param>
    public static ConversionResult Convert(
        string inputPath, VideoRecipe recipe, Action<double>? progress = null, CancellationToken cancel = default)
    {
        try
        {
            return ConvertCore(inputPath, recipe, progress ?? (_ => { }), cancel);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return ConversionResult.Fail("This file is no longer there.");
        }
        catch (Win32Exception)
        {
            return ConversionResult.Fail("The video converter couldn't start. Try downloading WorksThere again.");
        }
        catch (UnauthorizedAccessException)
        {
            return ConversionResult.Fail("Windows didn't let WorksThere read this video.");
        }
        catch (PathTooLongException)
        {
            return ConversionResult.Fail("The new file name is too long for Windows. Choose shorter names in Settings.");
        }
        catch (ConversionFailedException e)
        {
            return ConversionResult.Fail(e.Message);
        }
        catch (IOException e)
        {
            return ConversionResult.Fail($"The file couldn't be read or saved. {e.Message}");
        }
    }

    private sealed class ConversionFailedException(string message) : Exception(message);

    private static ConversionResult ConvertCore(
        string inputPath, VideoRecipe recipe, Action<double> progress, CancellationToken cancel)
    {
        using (File.OpenRead(inputPath)) { } // Gives a clear reason if the file can't be read.
        if (VideoTool.Read(inputPath, cancel) is not { } video)
            return ConversionResult.Fail("This isn't a video WorksThere can open.");
        if (video.Duration <= TimeSpan.Zero)
            return ConversionResult.Fail("This video couldn't be read. It may be damaged or incomplete.");

        if (recipe.Format == VideoFormat.Mp3 && video.AudioCodec is null)
            return ConversionResult.Fail("This video has no sound.");
        if ((recipe.Trim ?? new()).In(video.Duration) is not { } part)
            return ConversionResult.Fail("The trim times leave nothing to convert. Check the start and end.");

        var reshapes = recipe.Format != VideoFormat.Mp3 && recipe.Fix != ShapeFix.LeaveAsIs
            && recipe.Shape is { PhotosOnly: false } shape && !shape.Shows(video.Width, video.Height);
        if (reshapes)
            video = Reshape(video, recipe);

        // Cutting it would lose something, so that's left to the person.
        var tooLong = recipe.MaxLength is { } longest && part.Length > longest
            ? $" It's longer than the {longest.TotalMinutes:0} minutes allowed there."
            : "";
        var length = new FileInfo(inputPath).Length;
        // A copied video can only be cut at certain frames, so trimming means encoding.
        var playsAnywhere = recipe.Format == VideoFormat.Mp4 && !reshapes && part.Length == video.Duration
            && PlaysAnywhere(video, length, recipe.MaxBytes, recipe.MaxPicture ?? new());
        var works = playsAnywhere && recipe.Remove == MetadataKinds.None && IsMp4(inputPath, video);
        if (works && !recipe.Compresses)
            return new(Outcome.AlreadyWorks, inputPath, length, "Already works there, so no copy was needed." + tooLong);

        var (width, height) = (video.Width, video.Height);
        var options = new SaveOptions(
            recipe.Endings ?? NameEndings.None, VideoFormats.ExtensionFor(recipe.Format), recipe.SaveFolder,
            recipe.FallbackFolder, KeepsDate: !recipe.Remove.HasFlag(MetadataKinds.DateTaken));
        long bytes = 0;
        var isSmaller = true;
        var saved = FileSaver.Save(inputPath, options, temporary =>
        {
            var job = new Job(inputPath, temporary, video, part, recipe, progress, cancel);
            if (recipe.Format == VideoFormat.Gif)
                (width, height) = MakeGif(job);
            else if (recipe.Format == VideoFormat.Sticker)
                MakeSticker(job);
            else if (recipe.Format == VideoFormat.Mp3)
                MakeMp3(job);
            else if (!playsAnywhere)
                (width, height) = MakeMp4(job);
            else if (recipe.Compresses)
            {
                (width, height) = MakeMp4(job);
                isSmaller = new FileInfo(temporary).Length < length;
                if (!isSmaller && !works && !CopyStreams(job))
                    MakeMp4(job);
            }
            else if (!CopyStreams(job)) // Copying is quick and loses nothing.
                (width, height) = MakeMp4(job);
            bytes = new FileInfo(temporary).Length;
            return isSmaller || !works;
        }, cancel);
        if (works && !isSmaller)
            return new(Outcome.AlreadyWorks, inputPath, length, ConversionResult.AlreadySmall + tooLong);
        if (saved.Path is not { } output)
            return ConversionResult.Fail(saved.Note!);

        var notes = new List<string>();
        if (saved.Note is { } note)
            notes.Add(note);
        var wanted = (recipe.MaxPicture ?? new()).Fit(video.Width, video.Height);
        if (recipe.Format == VideoFormat.Gif)
            wanted = GifSize.Fit(wanted.Width, wanted.Height);
        if (width + 1 < wanted.Width || height + 1 < wanted.Height) // One pixel can go to make the sides even.
            notes.Add($"Made smaller to fit the size limit ({width} × {height} now, {video.Width} × {video.Height} before).");
        else if (width + 1 < video.Width || height + 1 < video.Height)
            notes.Add($"Made smaller to fit ({video.Width} × {video.Height} before).");
        if (recipe.Format == VideoFormat.Sticker && part.Length.TotalSeconds > StickerSeconds + 0.05)
            notes.Add("Stickers can only have the first 3 seconds.");
        if (tooLong.Length > 0)
            notes.Add(tooLong.Trim());
        return new(Outcome.Converted, output, bytes, notes.Count == 0 ? null : string.Join(" ", notes));
    }

    /// <summary>Cuts off or adds edges as the first step. Everything after it sees a video of the new size.</summary>
    private static VideoInfo Reshape(VideoInfo video, VideoRecipe recipe)
    {
        var (width, height) = Even(recipe.Shape!.Apply(recipe.Fix, video.Width, video.Height, recipe.Crop));
        var (x, y, _, _) = recipe.Shape.CropPixels(video.Width, video.Height, recipe.Crop);
        var step = recipe.Fix == ShapeFix.Crop
            ? $"crop={width}:{height}:{x}:{y}"
            : $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:{(recipe.Border == BorderColor.Black ? "black" : "white")}";
        return video with { Width = width, Height = height, Reshape = $"scale=iw*sar:ih,setsar=1,{step}," };
    }

    /// <summary>True when the video and sound can stay as they are, in an MP4.</summary>
    internal static bool PlaysAnywhere(VideoInfo video, long length, long? maxBytes, PictureLimit max) =>
        video is { VideoCodec: "h264", PixelFormat: "yuv420p", AudioCodec: null or "aac", IsHdr: false }
        && length <= (maxBytes ?? long.MaxValue)
        && max.Allows(video.Width, video.Height);

    internal static bool IsMp4(string path, VideoInfo video) =>
        Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) && video.Containers.Contains("mp4");

    /// <summary>How much data a video needs compared with high quality. Six steps of CRF double or halve it.</summary>
    internal static double SizeFactor(PhotoQuality quality) => Math.Pow(2, (Crf(PhotoQuality.High) - Crf(quality)) / 6.0);

    private static int Crf(PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 17,
        PhotoQuality.High => 20,
        PhotoQuality.Medium => 25,
        _ => 30,
    };

    /// <summary>Bytes per second of an MP4 at full size and high quality, without sound.</summary>
    internal static double SampleMp4Rate(string path, VideoInfo video, double clipSeconds, CancellationToken cancel)
    {
        // The middle of the picture is many times quicker than all of it, and tells nearly as much.
        var (width, height) = Even((Math.Min(video.Width, 1280), Math.Min(video.Height, 1280)));
        var whole = (double)video.Width * video.Height / ((double)width * height);
        var filter = $"{Upright(video.IsHdr)}scale=iw*sar:ih,setsar=1,crop={width}:{height},format=yuv420p";
        return whole * SampleRate(
            path, video, clipSeconds,
            ["-map", "0:V:0", "-vf", filter, "-c:v", "libx264", "-preset", "medium", "-crf", Whole(Crf(PhotoQuality.High)), .. Mp4], cancel);
    }

    /// <summary>Bytes per second of a GIF as <see cref="MakeGif"/> first tries it.</summary>
    internal static double SampleGifRate(string path, VideoInfo video, double clipSeconds, CancellationToken cancel)
    {
        var size = GifSize.Fit(video.Width, video.Height);
        var filter = GifFilter(video, size, Math.Min(FastestGif, video.FramesPerSecond));
        return SampleRate(path, video, clipSeconds, ["-filter_complex", filter, "-an", "-f", "gif"], cancel);
    }

    /// <summary>Encodes three short pieces and returns their average bytes per second.</summary>
    private static double SampleRate(
        string path, VideoInfo video, double clipSeconds, string[] arguments, CancellationToken cancel)
    {
        var length = video.Duration.TotalSeconds;
        var clip = Math.Min(clipSeconds, length);
        var file = Path.GetTempFileName();
        try
        {
            return new[] { 0.1, 0.45, 0.8 }.Average(part =>
            {
                VideoTool.Run(
                    ["-y", "-ss", Exact((length - clip) * part), "-t", Exact(clip), .. VideoTool.Input(path), .. arguments, file], cancel);
                return new FileInfo(file).Length / clip;
            });
        }
        finally
        {
            File.Delete(file);
        }
    }

    private sealed record Job(
        string Input, string Output, VideoInfo Video, (TimeSpan Start, TimeSpan Length) Part, VideoRecipe Recipe,
        Action<double> Progress, CancellationToken Cancel)
    {
        public double Seconds => Part.Length.TotalSeconds;
        public long MaxBytes => Recipe.MaxBytes ?? long.MaxValue;

        private string[] Cut => Part.Length == Video.Duration
            ? []
            : ["-ss", Exact(Part.Start.TotalSeconds), "-t", Exact(Part.Length.TotalSeconds)];

        /// <summary>Runs FFmpeg for this video. Returns false if the file became too large.</summary>
        public bool Run(IEnumerable<string> arguments, double from = 0, double to = 1, bool stopsWhenTooLarge = false)
        {
            var tooLarge = false;
            var (worked, text) = VideoTool.Run(
                ["-y", .. Cut, .. VideoTool.Input(Input), "-progress", "pipe:1", "-nostats", .. arguments],
                Cancel,
                (reached, written) =>
                {
                    Progress(from + (to - from) * Math.Clamp(reached.TotalSeconds / Seconds, 0, 1));
                    tooLarge = stopsWhenTooLarge && written > MaxBytes;
                    return !tooLarge;
                });
            if (tooLarge)
                return false;
            if (!worked)
                throw new ConversionFailedException(text.Contains("No space left on device") || text.Contains("not enough space")
                    ? "There isn't enough free space to save this video."
                    : "This video couldn't be converted. It may be damaged or incomplete.");
            return !stopsWhenTooLarge || new FileInfo(Output).Length <= MaxBytes;
        }
    }

    /// <summary>Moves the video and sound to an MP4 untouched. Returns false if that didn't give a usable file.</summary>
    private static bool CopyStreams(Job job)
    {
        try
        {
            // Some cameras also write the date and place between the frames.
            string[] cleaned = job.Recipe.Remove == MetadataKinds.None ? [] : ["-bsf:v", "filter_units=remove_types=6"];
            return job.Run([.. Streams, "-c", "copy", .. cleaned, .. Details(job), .. Mp4, job.Output])
                && new FileInfo(job.Output).Length <= job.MaxBytes;
        }
        catch (ConversionFailedException)
        {
            return false;
        }
    }

    private static readonly string[] Streams = ["-map", "0:V:0", "-map", "0:a:0?"];
    private static readonly string[] Mp4 = ["-f", "mp4"];

    /// <summary>
    /// Aims for the chosen quality first. If that is too large, it works out how much data each
    /// second may use, makes the picture smaller if needed, and encodes twice to land just under the limit.
    /// </summary>
    private static (uint Width, uint Height) MakeMp4(Job job)
    {
        var size = Even((job.Recipe.MaxPicture ?? new()).Fit(job.Video.Width, job.Video.Height));
        string[] sound = job.Video.AudioCodec is null ? [] : ["-c:a", "aac", "-ac", "2", "-b:a", "160k"];
        var quality = Crf(job.Recipe.Quality).ToString(CultureInfo.InvariantCulture);
        if (job.Run(
            [.. Streams, .. Picture(job.Video, size), "-crf", quality, .. sound, .. Details(job), .. Mp4, job.Output],
            stopsWhenTooLarge: job.Recipe.MaxBytes is not null))
            return size;

        var available = job.MaxBytes * 8 / job.Seconds * 0.97; // The rest is for the file's own bookkeeping.
        var soundRate = job.Video.AudioCodec is null ? 0 : available > 1_000_000 ? 128_000 : available > 400_000 ? 96_000 : 48_000;
        var notes = Path.Combine(Path.GetTempPath(), $"worksthere-{Guid.NewGuid():N}");
        try
        {
            var videoRate = available - soundRate;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (videoRate < SmallestVideoRate)
                    break;
                size = SizeFor(videoRate, size, job.Video.FramesPerSecond);
                string[] picture =
                [
                    .. Picture(job.Video, size), "-b:v", Whole(videoRate),
                    "-maxrate", Whole(videoRate * 2), "-bufsize", Whole(videoRate * 4), "-passlogfile", notes,
                ];
                job.Run(["-map", "0:V:0", .. picture, "-pass", "1", "-f", "null", "-"], 0, 0.4);
                if (sound.Length > 0)
                    sound[^1] = Whole(soundRate);
                job.Run([.. Streams, .. picture, "-pass", "2", .. sound, .. Details(job), .. Mp4, job.Output], 0.4, 1);

                var bytes = new FileInfo(job.Output).Length;
                if (bytes <= job.MaxBytes)
                    return size;
                videoRate *= 0.95 * job.MaxBytes / bytes;
            }
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(notes)!, Path.GetFileName(notes) + "*"))
                File.Delete(file);
        }
        throw new ConversionFailedException("This video is too long to be made that small. Try a larger size limit or a shorter video.");
    }

    /// <summary>The largest picture that still looks good at this rate.</summary>
    private static (uint Width, uint Height) SizeFor(double rate, (uint Width, uint Height) size, double framesPerSecond)
    {
        var pixels = rate / (BitsPerPixel * Math.Min(framesPerSecond, 30));
        double shortSide = Math.Min(size.Width, size.Height);
        var scale = Math.Sqrt(pixels / ((double)size.Width * size.Height));
        scale = Math.Min(1, Math.Max(scale, SmallestSide / shortSide));
        return scale >= 1 ? size : Even(((uint)(size.Width * scale), (uint)(size.Height * scale)));
    }

    /// <summary>
    /// Makes a GIF with its own set of 256 colors. If it is too large, the picture shrinks and
    /// then fewer frames are kept, whichever costs least to look at.
    /// </summary>
    private static (uint Width, uint Height) MakeGif(Job job)
    {
        var wanted = (job.Recipe.MaxPicture ?? new()).Fit(job.Video.Width, job.Video.Height);
        var size = GifSize.Fit(wanted.Width, wanted.Height);
        // GIFs count time in hundredths of a second, and these are the speeds that divide evenly.
        double[] speeds = [25, 20, 100 / 7.0, 12.5, 10];
        var speed = Array.FindIndex(speeds, s => s <= Math.Min(FastestGif, job.Video.FramesPerSecond + 0.5));
        speed = speed < 0 ? speeds.Length - 1 : speed;

        for (var attempt = 0; attempt < 12; attempt++)
        {
            var filter = GifFilter(job.Video, size, speeds[speed]);
            if (job.Run(
                ["-filter_complex", filter, "-an", "-map_metadata", "-1", "-loop", "0", "-f", "gif", job.Output],
                stopsWhenTooLarge: job.Recipe.MaxBytes is not null))
                return size;

            if (attempt % 2 == 1 && speed < speeds.Length - 1)
                speed++;
            else
                size = ((uint)(size.Width * 0.8), (uint)(size.Height * 0.8));
            if (Math.Max(size.Width, size.Height) < 160)
                break;
        }
        throw new ConversionFailedException("This video is too long for a GIF that small. Try a shorter video.");
    }

    /// <summary>Follows https://core.telegram.org/stickers: VP9, one side 512 pixels, 30 FPS and 3 seconds at most.</summary>
    private static void MakeSticker(Job job)
    {
        var scale = (double)StickerSide / Math.Max(job.Video.Width, job.Video.Height);
        var (width, height) = Even(((uint)Math.Round(job.Video.Width * scale), (uint)Math.Round(job.Video.Height * scale)));
        var seconds = Math.Min(StickerSeconds, job.Seconds);
        var filter = $"{Upright(job.Video.IsHdr)}{job.Video.Reshape}fps={Math.Min(30, job.Video.FramesPerSecond).ToString("0.###", CultureInfo.InvariantCulture)},"
            + $"scale={width}:{height}:flags=lanczos,setsar=1,format=yuv420p";
        var rate = job.MaxBytes * 8 / seconds * 0.85;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            job.Run(
            [
                "-t", seconds.ToString("0.###", CultureInfo.InvariantCulture), "-map", "0:V:0", "-an", "-vf", filter,
                "-c:v", "libvpx-vp9", "-b:v", Whole(rate), "-crf", "24", "-row-mt", "1", "-cpu-used", "2",
                "-map_metadata", "-1", "-map_chapters", "-1", "-f", "webm", job.Output,
            ]);
            var bytes = new FileInfo(job.Output).Length;
            if (bytes <= job.MaxBytes)
                return;
            rate *= 0.9 * job.MaxBytes / bytes;
        }
        throw new ConversionFailedException("This video has too much going on for a sticker. Try a calmer or shorter one.");
    }

    /// <summary>Bits per second.</summary>
    internal static int Mp3Rate(PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 320_000,
        PhotoQuality.High => 192_000,
        PhotoQuality.Medium => 128_000,
        _ => 96_000,
    };

    private static void MakeMp3(Job job)
    {
        var rate = Mp3Rate(job.Recipe.Quality);
        // MP3 only has these speeds, and the file is as large as they say.
        int[] speeds = [320_000, 256_000, 192_000, 160_000, 128_000, 96_000, 64_000, 48_000, 32_000];
        var most = job.Recipe.MaxBytes is null ? rate : (job.MaxBytes - 5_000) * 8 / job.Seconds;
        var speed = speeds.FirstOrDefault(s => s <= Math.Min(rate, most));
        if (speed == 0)
            throw new ConversionFailedException("This video is too long for sound that small. Try a larger size limit.");
        job.Run(
        [
            "-map", "0:a:0", "-vn", "-c:a", "libmp3lame", "-ac", "2", "-ar", "44100", "-b:a", Whole(speed),
            .. Tags(job), "-f", "mp3", job.Output,
        ]);
        if (new FileInfo(job.Output).Length > job.MaxBytes)
            throw new ConversionFailedException("The sound couldn't be made that small. Try a larger size limit.");
    }

    private static string GifFilter(VideoInfo video, (uint Width, uint Height) size, double framesPerSecond) =>
        $"[0:V:0]{Upright(video.IsHdr)}{video.Reshape}fps={framesPerSecond.ToString("0.###", CultureInfo.InvariantCulture)},"
        + $"scale={size.Width}:{size.Height}:flags=lanczos,setsar=1,split[a][b];"
        + "[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle";

    private static string[] Picture(VideoInfo video, (uint Width, uint Height) size) =>
    [
        "-vf", $"{Upright(video.IsHdr)}{video.Reshape}scale={size.Width}:{size.Height}:flags=lanczos,setsar=1,format=yuv420p",
        "-c:v", "libx264", "-preset", "medium",
    ];

    // HDR looks washed out on screens and apps that don't expect it. FFmpeg turns the picture upright by itself.
    internal static string Upright(bool isHdr) => isHdr
        ? "zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=mobius:desat=0,"
            + "zscale=t=bt709:m=bt709:r=tv,format=yuv420p,"
        : "";

    private static (uint Width, uint Height) Even((uint Width, uint Height) size) =>
        (Math.Max(2, size.Width & ~1u), Math.Max(2, size.Height & ~1u)); // H.264 needs even sides.

    internal static string Exact(double number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Whole(double number) => Math.Floor(number).ToString(CultureInfo.InvariantCulture);

    /// <summary>Says which hidden details the new file keeps. When unsure what a detail is, it goes.</summary>
    private static IEnumerable<string> Details(Job job) =>
        [.. Tags(job), "-movflags", job.Recipe.Remove == MetadataKinds.All ? "+faststart" : "+faststart+use_metadata_tags"];

    private static IEnumerable<string> Tags(Job job)
    {
        var remove = job.Recipe.Remove;
        if (remove == MetadataKinds.All)
            return ["-map_metadata", "-1", "-map_chapters", "-1"];

        List<string> arguments = [];
        foreach (var tag in job.Video.Tags.Keys.Where(t => remove.HasFlag(KindOf(t))))
            arguments.AddRange(["-metadata", tag + "=", "-metadata:s", tag + "="]);
        // FFmpeg leaves this one out unless it's told the date.
        if (!remove.HasFlag(MetadataKinds.DateTaken) && job.Video.Tags.TryGetValue("creation_time", out var created))
            arguments.AddRange(["-metadata", "creation_time=" + created]);
        if (remove.HasFlag(MetadataKinds.NamesAndNotes))
            arguments.AddRange(["-map_chapters", "-1"]);
        return arguments;
    }

    private static MetadataKinds KindOf(string tag)
    {
        tag = tag.Replace("quicktime", "", StringComparison.OrdinalIgnoreCase); // Not a time.
        bool Has(params string[] parts) => parts.Any(p => tag.Contains(p, StringComparison.OrdinalIgnoreCase));
        return Has("location", "gps", "xyz", "geo") ? MetadataKinds.Location
            : Has("date", "creation", "time", "year") ? MetadataKinds.DateTaken
            : Has("make", "model", "software", "camera", "lens", "device", "android", "encoder", "vendor") ? MetadataKinds.Camera
            : MetadataKinds.NamesAndNotes;
    }
}
