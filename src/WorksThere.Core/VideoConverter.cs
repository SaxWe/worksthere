using System.ComponentModel;
using System.Globalization;

namespace WorksThere.Core;

/// <summary>What one video conversion should produce. The parts match <see cref="PhotoRecipe"/>.</summary>
/// <param name="HasSteadyFrames">Whether every frame lasts equally long, which phones don't always do.</param>
/// <param name="KeepsCommonSound">Whether MP3 and M4A both work, whichever is asked for.</param>
/// <param name="KeepsFormat">Whether a video that is small enough stays exactly as it is, whatever kind it is.</param>
/// <param name="VideoRate">Bits per second for the picture, or null to follow the quality.</param>
/// <param name="Turn">How far to turn the picture before anything else changes.</param>
/// <param name="RemovesSound">Whether the new video has no sound. Files that are only sound keep it.</param>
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
    CropPlace? Crop = null,
    VideoEncoding? Encoding = null,
    double? MaxFrameRate = null,
    bool HasSteadyFrames = false,
    long? VideoRate = null,
    bool KeepsCommonSound = false,
    OriginalFile? Replaces = null,
    bool KeepsFormat = false,
    Turn Turn = Turn.None,
    bool RemovesSound = false)
{
    /// <summary>
    /// The recipe for a video that keeps its format. It keeps its encoding too when the picture can be copied,
    /// so nothing is lost. If it has to be made again, it gets the usual one.
    /// </summary>
    internal VideoRecipe KeepingEncodingOf(VideoInfo video, long length)
    {
        if (!KeepsFormat || Trim is not null || Turn != Turn.None)
            return this;
        var same = VideoEncodings.For(Format).Where(e => e.CodecName() == video.VideoCodec).Select(e => this with { Encoding = e });
        return same.FirstOrDefault(r => VideoConverter.Fits(video, length, r)) ?? this;
    }

    /// <summary>The picked encoding, or the usual one when the format can't have it.</summary>
    internal VideoEncoding EncodingInUse => VideoEncodings.Pick(Format, Encoding);
}

/// <summary>
/// Converts one video at a time to another kind of video, a GIF, a sticker or only its sound.
/// Only changes the original if it should be replaced, and never uses the network.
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
            return ConversionResult.Fail(e.Message, e.Details);
        }
        catch (IOException e)
        {
            return ConversionResult.Fail($"The file couldn't be read or saved. {e.Message}");
        }
    }

    private sealed class ConversionFailedException(string message, string? details = null) : Exception(message)
    {
        public string? Details { get; } = details;
    }

    private static ConversionResult ConvertCore(
        string inputPath, VideoRecipe recipe, Action<double> progress, CancellationToken cancel)
    {
        using (File.OpenRead(inputPath)) { } // Gives a clear reason if the file can't be read.
        var (seen, text, code) = VideoTool.Inspect(inputPath, cancel);
        if (seen is not { } video)
            return VideoProblem.Explain(inputPath, text, code);
        if (video.VideoCodec == "gif" && KeepsGif(video, inputPath, recipe))
            return new(Outcome.AlreadyWorks, inputPath, new FileInfo(inputPath).Length, "Already works there, so no copy was needed.");
        if (video.Duration <= TimeSpan.Zero)
            return ConversionResult.Fail(
                $"This {(video.IsSound ? "sound" : "video")} couldn't be read. It may be damaged or incomplete.", VideoProblem.Details(inputPath, text, code));

        if (recipe.Format.IsSound() && video.AudioCodec is null)
            return ConversionResult.Fail("This video has no sound.");
        if ((recipe.Trim ?? new()).In(video.Duration) is not { } part)
            return ConversionResult.Fail("The trim times leave nothing to convert. Check the start and end.");

        // Keeping the kind it has loses nothing.
        if (video.IsSound && recipe.KeepsCommonSound && SoundFormats.IsKind(inputPath, video, VideoFormat.M4a))
            recipe = recipe with { Format = VideoFormat.M4a };

        if (recipe.Format.IsSound() || video.IsSound)
            recipe = recipe with { Turn = Turn.None, RemovesSound = false };
        else if (recipe.Format is VideoFormat.Gif or VideoFormat.Sticker)
            recipe = recipe with { RemovesSound = false }; // These never have any, which isn't worth naming.
        if (recipe.Turn != Turn.None)
        {
            var (turnedWidth, turnedHeight) = recipe.Turn.Apply(video.Width, video.Height);
            video = video with { Width = turnedWidth, Height = turnedHeight, Reshape = $"scale=iw*sar:ih,setsar=1,{recipe.Turn.Filter()}" };
        }
        // Without its sound, the picture can still be copied as it is.
        var silences = recipe.RemovesSound && video.AudioCodec is not null;
        if (silences)
            video = video with { AudioCodec = null };

        var reshapes = !recipe.Format.IsSound()
            && recipe.Shape is { PhotosOnly: false } shape && shape.Changes(recipe.Fix, video.Width, video.Height, recipe.Crop);
        var original = video;
        if (reshapes)
            video = Reshape(video, recipe);
        reshapes |= recipe.Turn != Turn.None;

        // Cutting it would lose something, so that's left to the person.
        var tooLong = recipe.MaxLength is { } longest && part.Length > longest
            ? $" It's longer than the {Describe(longest)} allowed there."
            : "";
        var length = new FileInfo(inputPath).Length;
        // A copied video can only be cut at certain frames, so trimming means encoding.
        recipe = recipe.KeepingEncodingOf(video, length);
        var staysAsIs = !reshapes && !silences && part.Length == video.Duration && StaysAsIs(inputPath, video, length, recipe);
        var canCopy = !reshapes && part.Length == video.Duration
            && (video.IsSound
                ? length <= (recipe.MaxBytes ?? long.MaxValue) && SoundFormats.IsKind(inputPath, video, recipe.Format)
                : Fits(video, length, recipe));
        var works = staysAsIs
            || (canCopy && !silences && recipe.Remove == MetadataKinds.None && (video.IsSound || IsKind(inputPath, video, recipe.Format)));
        if (works && (!recipe.Compresses || recipe.Format.IsLossless()))
            return new(Outcome.AlreadyWorks, inputPath, length, "Already works there, so no copy was needed." + tooLong);

        var (width, height) = (video.Width, video.Height);
        var endings = (recipe.Endings ?? NameEndings.None).AfterTurning(recipe.Turn);
        var options = new SaveOptions(
            silences ? endings.AfterSilencing() : endings, VideoFormats.ExtensionFor(recipe.Format), recipe.SaveFolder,
            recipe.FallbackFolder, KeepsDate: !recipe.Remove.HasFlag(MetadataKinds.DateTaken),
            // One pixel can go to make the sides even, which isn't worth naming.
            IsResized: () => !recipe.Format.IsSound()
                && (Math.Abs((long)width - original.Width) > 1 || Math.Abs((long)height - original.Height) > 1),
            Replaces: recipe.Replaces is not { } replaced ? null
                : video.HasMoreTracks ? replaced with { Loss = "it has more sound tracks or subtitles" }
                : recipe.Format == VideoFormat.Gif && video.AudioCodec is not null ? replaced with { Loss = "a GIF has no sound" }
                : replaced);
        long bytes = 0;
        var isSmaller = true;
        var saved = FileSaver.Save(inputPath, options, temporary =>
        {
            var job = new Job(inputPath, temporary, video, part, recipe, progress, cancel);
            if (recipe.Format == VideoFormat.Gif)
                (width, height) = MakeGif(job);
            else if (recipe.Format == VideoFormat.Sticker)
                MakeSticker(job);
            else if (recipe.Format.IsSound())
            {
                if (!canCopy || works || !CopySound(job))
                    MakeSound(job);
                isSmaller = !works || new FileInfo(temporary).Length < length;
            }
            else if (!canCopy)
                (width, height) = MakeVideo(job, staysNear: true);
            else if (recipe.Compresses)
            {
                (width, height) = MakeVideo(job);
                isSmaller = new FileInfo(temporary).Length < length;
                if (!isSmaller && !works && !CopyStreams(job))
                    MakeVideo(job);
            }
            else if (!CopyStreams(job)) // Copying is quick and loses nothing.
                (width, height) = MakeVideo(job);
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
        if (!recipe.Format.IsSound() && recipe.Format is not (VideoFormat.Gif or VideoFormat.Sticker)
            && bytes > length * (part.Length / video.Duration) * 1.05 && bytes - length * (part.Length / video.Duration) > 20_000)
            notes.Add(recipe.VideoRate is not null ? "That's larger than the original, because of the bitrate you typed."
                : recipe.Quality == PhotoQuality.Low ? "That's larger than the original, which was already compressed more."
                : "That's larger than the original, which was already compressed more. Pick a lower quality to make it smaller.");
        if (recipe.Format == VideoFormat.Sticker && part.Length.TotalSeconds > StickerSeconds + 0.05)
            notes.Add("Stickers can only have the first 3 seconds.");
        if (tooLong.Length > 0)
            notes.Add(tooLong.Trim());
        return new(Outcome.Converted, output, bytes, notes.Count == 0 ? null : string.Join(" ", notes)) { ReplacedOriginal = saved.IsReplaced };
    }

    /// <summary>Cuts off or adds edges as the first step. Everything after it sees a video of the new size.</summary>
    private static VideoInfo Reshape(VideoInfo video, VideoRecipe recipe)
    {
        var (width, height) = Even(recipe.Shape!.Apply(recipe.Fix, video.Width, video.Height, recipe.Crop));
        var (x, y, _, _) = recipe.Shape.CropPixels(video.Width, video.Height, recipe.Crop);
        var step = recipe.Fix == ShapeFix.Crop
            ? $"crop={width}:{height}:{x}:{y}"
            : $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:{(recipe.Border == BorderColor.Black ? "black" : "white")}";
        return video with { Width = width, Height = height, Reshape = $"{video.Reshape}scale=iw*sar:ih,setsar=1,{step}," };
    }

    private static string Describe(TimeSpan time) =>
        time.TotalMinutes < 2 && time.Seconds == 0 ? $"{time.TotalSeconds:0} seconds"
        : time.TotalHours >= 2 ? $"{time.TotalHours:0} hours"
        : $"{Math.Floor(time.TotalMinutes):0} minutes" + (time.Seconds > 0 ? $" {time.Seconds} seconds" : "");

    /// <summary>True when the picture and sound can stay as they are.</summary>
    internal static bool Fits(VideoInfo video, long length, VideoRecipe recipe)
    {
        var encoding = recipe.EncodingInUse;
        return recipe.Format is VideoFormat.Mp4 or VideoFormat.Mov or VideoFormat.Mkv or VideoFormat.WebM
            && video.VideoCodec == encoding.CodecName()
            // Many players only open the plain kind of H.264. The newer encodings are often used for more colors.
            && (encoding != VideoEncoding.H264 || video is { PixelFormat: "yuv420p", IsHdr: false })
            && (video.AudioCodec, recipe.Format) is (null, _) or ("aac", not VideoFormat.WebM) or ("opus" or "vorbis", VideoFormat.WebM)
                or ("mp3" or "opus" or "flac" or "ac3" or "eac3", VideoFormat.Mkv)
            && length <= (recipe.MaxBytes ?? long.MaxValue)
            && (recipe.MaxPicture ?? new()).Allows(video.Width, video.Height)
            && video.FramesPerSecond <= (recipe.MaxFrameRate ?? double.MaxValue) + 0.5;
    }

    internal static bool IsKind(string path, VideoInfo video, VideoFormat format) =>
        Path.GetExtension(path).Equals(VideoFormats.ExtensionFor(format), StringComparison.OrdinalIgnoreCase)
        && video.Containers.Contains(format switch { VideoFormat.Mkv or VideoFormat.WebM => "matroska", VideoFormat.Mov => "mov", _ => "mp4" });

    /// <summary>True when a video of any kind can stay, because it keeps its format and is small enough. Its name has to be right.</summary>
    internal static bool StaysAsIs(string path, VideoInfo video, long length, VideoRecipe recipe) =>
        recipe is { KeepsFormat: true, Remove: MetadataKinds.None } && !video.IsSound
        && length <= (recipe.MaxBytes ?? long.MaxValue)
        && (recipe.MaxPicture ?? new()).Allows(video.Width, video.Height)
        && (VideoFormats.Of(path) is not { } named || IsKind(path, video, named));

    /// <summary>True for a GIF that is wanted as a GIF and needs no change.</summary>
    internal static bool KeepsGif(VideoInfo video, string path, VideoRecipe recipe) =>
        recipe is { Format: VideoFormat.Gif, Remove: MetadataKinds.None, Trim: null, Turn: Turn.None }
        && new FileInfo(path).Length <= (recipe.MaxBytes ?? long.MaxValue)
        && (recipe.MaxPicture ?? new()).Allows(video.Width, video.Height)
        && (recipe.Shape is null || recipe.Shape.PhotosOnly || !recipe.Shape.Changes(recipe.Fix, video.Width, video.Height, recipe.Crop));

    /// <summary>Bytes per second at full size and high quality, without sound.</summary>
    internal static double SampleVideoRate(
        string path, VideoInfo video, VideoEncoding encoding, double clipSeconds, CancellationToken cancel)
    {
        // The middle of the picture is many times quicker than all of it, and tells nearly as much.
        var (width, height) = Even((Math.Min(video.Width, 1280), Math.Min(video.Height, 1280)));
        var whole = (double)video.Width * video.Height / ((double)width * height);
        var filter = $"{Upright(video.IsHdr)}scale=iw*sar:ih,setsar=1,crop={width}:{height},format=yuv420p";
        return whole * SampleRate(
            path, video, clipSeconds,
            ["-map", "0:V:0", "-vf", filter, .. encoding.Encoder(), .. encoding.Quality(PhotoQuality.High), "-f", "matroska"], cancel);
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
            {
                if (text.Contains("No space left on device") || text.Contains("not enough space"))
                    throw new ConversionFailedException("There isn't enough free space to save this video.");
                if (VideoTool.IsRareKind(text))
                    throw new ConversionFailedException(
                        $"This {(Video.IsSound ? "sound" : "video")} is of a rare kind that WorksThere doesn't open.", VideoProblem.Details(Input, text, 1));
                throw new ConversionFailedException(
                    $"This {(Video.IsSound ? "sound" : "video")} couldn't be converted. It may be damaged or incomplete.", VideoProblem.Details(Input, text, 1));
            }
            return !stopsWhenTooLarge || new FileInfo(Output).Length <= MaxBytes;
        }
    }

    /// <summary>Moves the video and sound to an MP4 untouched. Returns false if that didn't give a usable file.</summary>
    private static bool CopyStreams(Job job)
    {
        try
        {
            // Some cameras also write the date and place between the frames.
            string[] cleaned = job.Recipe.Remove == MetadataKinds.None ? [] : job.Recipe.EncodingInUse switch
            {
                VideoEncoding.H264 => ["-bsf:v", "filter_units=remove_types=6"],
                VideoEncoding.H265 => ["-bsf:v", "filter_units=remove_types=39-40"],
                VideoEncoding.Av1 => ["-bsf:v", "av1_metadata=delete_padding=1"],
                _ => [],
            };
            return job.Run([.. Streams(job), "-c", "copy", .. cleaned, .. Mark(job), .. Details(job), .. Container(job), job.Output])
                && new FileInfo(job.Output).Length <= job.MaxBytes;
        }
        catch (ConversionFailedException)
        {
            return false;
        }
    }

    private static string[] Streams(Job job) => ["-map", "0:V:0", .. job.Video.AudioCodec is null ? [] : Sound(job)];

    private static string[] Sound(Job job) => ["-map", "0:" + Whole(job.Video.AudioStream)];

    private static string[] Container(Job job) => job.Recipe.Format switch
    {
        VideoFormat.Mov => ["-f", "mov"],
        VideoFormat.Mkv => ["-f", "matroska"],
        VideoFormat.WebM => ["-f", "webm"],
        _ => ["-f", "mp4"],
    };

    // Apple's players only open H.265 with this mark.
    private static string[] Mark(Job job) =>
        job.Recipe is { EncodingInUse: VideoEncoding.H265, Format: VideoFormat.Mp4 or VideoFormat.Mov } ? ["-tag:v", "hvc1"] : [];

    /// <summary>
    /// Aims for the chosen quality first. If that is too large, it works out how much data each
    /// second may use, makes the picture smaller if needed, and encodes twice to land just under the limit.
    /// </summary>
    /// <param name="staysNear">Whether a file that gets larger than the original is made again, closer to its size.</param>
    private static (uint Width, uint Height) MakeVideo(Job job, bool staysNear = false)
    {
        // Without a tight limit, staying near the original's size is only a wish.
        var useful = staysNear ? UsefulBytes(job.Video, new FileInfo(job.Input).Length, job.Part.Length, job.Recipe) : null;
        var isWish = useful < job.MaxBytes;
        var original = job;
        if (isWish)
            job = job with { Recipe = job.Recipe with { MaxBytes = useful } };
        var recipe = job.Recipe;
        var encoding = recipe.EncodingInUse;
        var size = Even((recipe.MaxPicture ?? new()).Fit(job.Video.Width, job.Video.Height));
        string[] sound = job.Video.AudioCodec is null ? []
            : [.. recipe.Format == VideoFormat.WebM ? (string[])["-c:a", "libopus"] : ["-c:a", "aac"], "-ar", "48000", "-ac", "2", "-b:a", "160k"];
        string[] rate = recipe.VideoRate is { } picked
            ? ["-b:v", Whole(picked), "-maxrate", Whole(picked * 1.5), "-bufsize", Whole(picked * 3.0)]
            : encoding.Quality(recipe.Quality);
        string[] ending = [.. Mark(job), .. Details(job), .. Container(job), job.Output];
        if (job.Run([.. Streams(job), .. Picture(job, size), .. rate, .. sound, .. ending], stopsWhenTooLarge: recipe.MaxBytes is not null))
            return size;

        var available = job.MaxBytes * 8 / job.Seconds * 0.97; // The rest is for the file's own bookkeeping.
        var soundRate = job.Video.AudioCodec is null ? 0 : available > 1_000_000 ? 128_000 : available > 400_000 ? 96_000 : 48_000;
        var notes = Path.Combine(Path.GetTempPath(), $"worksthere-{Guid.NewGuid():N}");
        try
        {
            var videoRate = available - soundRate;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                // Encoders can use twice what they were asked for in a short video, so later tries may ask for less.
                if (videoRate < (attempt == 0 ? SmallestVideoRate : SmallestVideoRate / 2))
                    break;
                if (!isWish)
                    size = SizeFor(videoRate, size, job.Video.FramesPerSecond);
                string[] picture =
                    [.. Picture(job, size), "-b:v", Whole(videoRate), "-maxrate", Whole(videoRate * 2), "-bufsize", Whole(videoRate * 4)];
                // A first look at the whole video spends the data better. The other encoders can't share theirs in the same way.
                string[] second = [];
                if (encoding == VideoEncoding.H264)
                {
                    job.Run(["-map", "0:V:0", .. picture, "-passlogfile:v", notes, "-pass:v", "1", "-f", "null", "-"], 0, 0.4);
                    second = ["-passlogfile:v", notes, "-pass:v", "2"];
                }
                if (sound.Length > 0)
                    sound[^1] = Whole(soundRate);
                job.Run([.. Streams(job), .. picture, .. second, .. sound, .. ending], second.Length > 0 ? 0.4 : 0, 1);

                var bytes = new FileInfo(job.Output).Length;
                if (bytes <= job.MaxBytes)
                    return size;
                if (isWish && bytes <= original.MaxBytes && (bytes <= job.MaxBytes * 1.05 || attempt > 0))
                    return size; // Near enough, and another try would take as long again.
                videoRate *= 0.95 * job.MaxBytes / bytes;
            }
            if (isWish)
            {
                // Too little data to look good. The chosen quality decides instead.
                original.Run([.. Streams(job), .. Picture(job, size), .. rate, .. sound, .. ending]);
                if (new FileInfo(job.Output).Length <= original.MaxBytes)
                    return size;
            }
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(notes)!, Path.GetFileName(notes) + "*"))
                File.Delete(file);
        }
        throw new ConversionFailedException("This video is too long to be made that small. Try a larger size limit or a shorter video.");
    }

    /// <summary>
    /// The size from which more data only keeps the marks that the original's own compression left. An
    /// encoding that needs more space for the same picture gets it. Null when the person decided about the size, or wants the most.
    /// </summary>
    internal static long? UsefulBytes(VideoInfo video, long length, TimeSpan part, VideoRecipe recipe)
    {
        if (recipe.VideoRate is not null || recipe.Quality == PhotoQuality.Highest || video.Duration <= TimeSpan.Zero)
            return null;
        // Roughly how much each needs next to H.264.
        double Needs(string codec) => codec switch { "hevc" => 0.6, "vp9" => 0.65, "av1" => 0.5, "h264" => 1, _ => 1.5 };
        var more = Math.Max(1, Needs(recipe.EncodingInUse.CodecName()) / Needs(video.VideoCodec));
        return (long)(length * (part / video.Duration) * more);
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

    // Cameras often use these exact speeds, and a video's average is only close to one.
    private static readonly double[] UsualSpeeds = [24_000 / 1001.0, 24, 25, 30_000 / 1001.0, 30, 48, 50, 60_000 / 1001.0, 60];

    /// <summary>The filter that slows a video to the most frames allowed or makes them steady, or nothing.</summary>
    private static string Frames(Job job)
    {
        var (now, most) = (job.Video.FramesPerSecond, job.Recipe.MaxFrameRate ?? double.MaxValue);
        if (now <= most + 0.5 && !job.Recipe.HasSteadyFrames)
            return "";
        var speed = now > most + 0.5 ? most : UsualSpeeds.MinBy(s => Math.Abs(s - now));
        if (now <= most + 0.5 && Math.Abs(speed - now) > now * 0.02)
            speed = now;
        return $"fps={speed.ToString("0.#####", CultureInfo.InvariantCulture)},";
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

    /// <summary>Bits per second of an MP3 or M4A.</summary>
    internal static int SoundRate(PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 320_000,
        PhotoQuality.High => 192_000,
        PhotoQuality.Medium => 128_000,
        _ => 96_000,
    };

    /// <summary>Copies the sound untouched, for when only hidden details go. Returns false if that isn't possible.</summary>
    private static bool CopySound(Job job)
    {
        if (job.Recipe.Compresses && !job.Recipe.Format.IsLossless())
            return false;
        try
        {
            return job.Run([.. Sound(job), .. Cover(job), "-c:a", "copy", .. SoundEnding(job), job.Output]);
        }
        catch (ConversionFailedException)
        {
            return false;
        }
    }

    private static string[] SoundEnding(Job job) => job.Recipe.Format switch
    {
        VideoFormat.M4a => [.. Details(job), "-f", "ipod"],
        VideoFormat.Wav => [.. Tags(job), "-f", "wav"],
        VideoFormat.Flac => [.. Tags(job), "-f", "flac"],
        _ => [.. Tags(job), "-f", "mp3"],
    };

    /// <summary>Keeps the cover of a song. The picture of a video is left out.</summary>
    private static string[] Cover(Job job) =>
        job.Video.HasCover && job.Recipe.Format != VideoFormat.Wav && job.Recipe.Remove == MetadataKinds.None
            ? ["-map", "0:v:0", "-c:v", "copy", "-disposition:v:0", "attached_pic"]
            : ["-vn"];

    private static void MakeSound(Job job)
    {
        var format = job.Recipe.Format;
        if (format.IsLossless())
        {
            string[] kept = format == VideoFormat.Wav ? ["-c:a", "pcm_s16le"] : ["-c:a", "flac", "-sample_fmt", "s16"];
            if (!job.Run(
                [.. Sound(job), .. Cover(job), .. kept, "-ac", Whole(job.Video.Channels), .. SoundEnding(job), job.Output],
                stopsWhenTooLarge: job.Recipe.MaxBytes is not null))
                throw new ConversionFailedException("WAV and FLAC keep every detail, so this can't be made that small. Try MP3 or M4A.");
            return;
        }

        var rate = SoundRate(job.Recipe.Quality);
        // MP3 only has these speeds, and the file is as large as they say.
        int[] speeds = [320_000, 256_000, 192_000, 160_000, 128_000, 96_000, 64_000, 48_000, 32_000];
        var most = job.Recipe.MaxBytes is null ? rate : (job.MaxBytes - 5_000) * 8 / job.Seconds * (format == VideoFormat.M4a ? 0.95 : 1);
        var speed = speeds.FirstOrDefault(s => s <= Math.Min(rate, most));
        if (speed == 0)
            throw new ConversionFailedException("This is too long for sound that small. Try a larger size limit.");
        string[] kind = format == VideoFormat.M4a ? ["-c:a", "aac", "-ar", "48000"] : ["-c:a", "libmp3lame", "-ar", "44100"];
        job.Run([.. Sound(job), .. Cover(job), .. kind, "-ac", "2", "-b:a", Whole(speed), .. SoundEnding(job), job.Output]);
        if (new FileInfo(job.Output).Length > job.MaxBytes)
            throw new ConversionFailedException("The sound couldn't be made that small. Try a larger size limit.");
    }

    private static string GifFilter(VideoInfo video, (uint Width, uint Height) size, double framesPerSecond) =>
        $"[0:V:0]{Upright(video.IsHdr)}{video.Reshape}fps={framesPerSecond.ToString("0.###", CultureInfo.InvariantCulture)},"
        + $"scale={size.Width}:{size.Height}:flags=lanczos,setsar=1,split[a][b];"
        + "[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle";

    private static string[] Picture(Job job, (uint Width, uint Height) size) =>
    [
        "-vf", $"{Upright(job.Video.IsHdr)}{job.Video.Reshape}{Frames(job)}scale={size.Width}:{size.Height}:flags=lanczos,setsar=1,format=yuv420p",
        .. job.Recipe.EncodingInUse.Encoder(),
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
    // The names a phone gives to details would hide the name and cover of a song from music players.
    private static IEnumerable<string> Details(Job job) =>
        job.Recipe.Format is VideoFormat.Mkv or VideoFormat.WebM ? Tags(job)
        : [.. Tags(job), "-movflags", job.Recipe.Remove == MetadataKinds.All || job.Video.IsSound ? "+faststart" : "+faststart+use_metadata_tags"];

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
