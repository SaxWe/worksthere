using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorksThere.Core;

/// <summary>What FFmpeg says about a video. Width and height are as the video looks, after turning.</summary>
/// <param name="Containers">FFmpeg's names for the kind of file, such as "mov,mp4,m4a".</param>
/// <param name="AudioStream">The stream number of the first sound FFmpeg can play. An iPhone can add one it can't.</param>
/// <param name="Tags">Hidden details by name, from the file and from its video and audio.</param>
internal sealed record VideoInfo(
    string Containers,
    TimeSpan Duration,
    string VideoCodec,
    string PixelFormat,
    uint Width,
    uint Height,
    double FramesPerSecond,
    bool IsHdr,
    string? AudioCodec,
    int SampleRate,
    int Channels,
    int AudioStream,
    IReadOnlyDictionary<string, string> Tags)
{
    /// <summary>FFmpeg filters that give the picture another shape first, or nothing.</summary>
    public string Reshape { get; init; } = "";

    /// <summary>True for a sound file, which can still have a cover.</summary>
    public bool IsSound { get; init; }

    /// <summary>True when a sound file has a cover that can be kept.</summary>
    public bool HasCover { get; init; }

    /// <summary>True when there is a second sound or picture that FFmpeg can play, or subtitles. Only the first ones are converted.</summary>
    public bool HasMoreTracks { get; init; }
}

/// <summary>Runs the FFmpeg program that comes with WorksThere.</summary>
internal static partial class VideoTool
{
    // Only kinds of files WorksThere opens. Playlists could point FFmpeg at other files.
    private const string Containers = "mov,matroska,avi,asf,flv,mpeg,mpegts,gif,mp3,wav,flac,ogg,aac,aiff,caf,amr";

    /// <summary>
    /// The decoders that may be used: the ones for what phones, cameras, computers and websites make. FFmpeg has
    /// hundreds more for old and rare files, and each could have a flaw that a hostile file uses.
    /// </summary>
    private static readonly string Decoders = string.Join(',',
        "h264", "hevc", "av1", "libdav1d", "libaom-av1", "vp8", "vp9", "libvpx", "libvpx-vp9",
        "mpeg4", "msmpeg4v1", "msmpeg4v2", "msmpeg4", "h263", "flv", "vp6", "vp6a", "vp6f", "mpeg1video", "mpeg2video", "mpegvideo",
        "wmv1", "wmv2", "wmv3", "vc1", "mjpeg", "png", "gif", "prores", "dnxhd", "dvvideo", "theora", "rawvideo",
        "aac", "aac_latm", "mp3", "mp3float", "mp2", "mp2float", "ac3", "eac3", "dca", "truehd", "opus", "libopus", "vorbis", "libvorbis",
        "flac", "alac", "wmav1", "wmav2", "wmapro", "wmalossless", "amrnb", "amrwb", "libopencore_amrnb", "libopencore_amrwb",
        "pcm_u8", "pcm_s8", "pcm_s16le", "pcm_s16be", "pcm_s24le", "pcm_s24be", "pcm_s32le", "pcm_s32be", "pcm_f32le", "pcm_f32be",
        "pcm_f64le", "pcm_f64be", "pcm_alaw", "pcm_mulaw", "pcm_bluray", "pcm_dvd", "adpcm_ms", "adpcm_ima_wav", "adpcm_ima_qt", "adpcm_swf",
        "nellymoser", "speex", "libspeex");

    // Never the network, even if a file asks for it.
    private static readonly string[] Safety =
        ["-hide_banner", "-nostdin", "-protocol_whitelist", "file,pipe", "-format_whitelist", Containers, "-codec_whitelist", Decoders];

    /// <summary>
    /// The program's full path. It is never searched for, so another program with the
    /// same name can't take its place.
    /// </summary>
    public static string Program { get; set; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");

    /// <summary>True when FFmpeg stopped because the file needs a decoder that isn't in the list.</summary>
    public static bool IsRareKind(string text) => text.Contains("not on whitelist", StringComparison.OrdinalIgnoreCase);

    public static string[] Input(string path) => [.. Safety, "-i", "file:" + Path.GetFullPath(path)];

    /// <summary>Reads the details of a video or sound, or returns null if it isn't one.</summary>
    public static VideoInfo? Read(string path, CancellationToken cancel) => Inspect(path, cancel).Video;

    /// <summary>Like <see cref="Read"/>, with what FFmpeg said, to explain a file that can't be opened.</summary>
    public static (VideoInfo? Video, string Text, int ExitCode) Inspect(string path, CancellationToken cancel)
    {
        // Copying nothing makes FFmpeg describe the file without converting it.
        var (code, text) = Launch([.. Input(path), "-map", "0:V:0", "-c", "copy", "-t", "0", "-f", "null", "-"], cancel);
        return (SoundFormats.HasSoundExtension(path) ? ParseSound(text) : Parse(text), text, code);
    }

    internal static VideoInfo? Parse(string text)
    {
        var input = text.Split("Output #0")[0];
        var kind = InputLine().Match(input);
        // The lowest number is the one that "-map 0:V:0" picks. The list can have another order.
        if (!kind.Success || VideoLine().Matches(input).MinBy(v => int.Parse(v.Groups["stream"].Value)) is not { } video)
            return null;

        var (width, height) = (uint.Parse(video.Groups["w"].Value), uint.Parse(video.Groups["h"].Value));
        if (width == 0 || height == 0)
            return null;
        if (PixelShape().Match(video.Value) is { Success: true } shape && shape.Groups[2].Value != "0")
            width = (uint)Math.Max(1, Math.Round(width * double.Parse(shape.Groups[1].Value) / double.Parse(shape.Groups[2].Value)));
        if (Rotation().Match(input[video.Index..]) is { Success: true } turn
            && Math.Abs(Math.Round(Number(turn.Groups[1].Value) / 90)) % 2 == 1)
            (width, height) = (height, width);

        var frames = Frames().Match(video.Value) is { Success: true } rate ? Number(rate.Groups[1].Value) : 30;
        return Describe(input, kind) with
        {
            VideoCodec = video.Groups["codec"].Value,
            PixelFormat = video.Groups["pixels"].Value,
            Width = width,
            Height = height,
            FramesPerSecond = frames is > 0 and < 1000 ? frames : 30,
            IsHdr = video.Value.Contains("smpte2084") || video.Value.Contains("arib-std-b67"),
        };
    }

    /// <summary>Like <see cref="Parse"/> for a file with only sound.</summary>
    private static VideoInfo? ParseSound(string text)
    {
        var input = text.Split("Output #0")[0];
        return InputLine().Match(input) is { Success: true } kind && Describe(input, kind) is { AudioCodec: not null } sound
            ? sound with { IsSound = true, HasCover = CoverLine().IsMatch(input) }
            : null;
    }

    /// <summary>Everything apart from the picture.</summary>
    private static VideoInfo Describe(string input, Match kind)
    {
        var duration = DurationLine().Match(input) is { Success: true } time
            ? TimeSpan.FromSeconds(int.Parse(time.Groups[1].Value) * 3600 + int.Parse(time.Groups[2].Value) * 60 + Number(time.Groups[3].Value))
            : TimeSpan.Zero;

        var audio = AudioLine().Matches(input)
            .Where(a => a.Groups["codec"].Value is not ("none" or "apple_apac"))
            .MinBy(a => int.Parse(a.Groups["stream"].Value));

        return new(
            kind.Groups[1].Value,
            duration,
            "",
            "",
            0,
            0,
            0,
            false,
            audio?.Groups["codec"].Value,
            audio is null ? 0 : int.Parse(audio.Groups["rate"].Value),
            audio?.Groups["layout"].Value == "mono" ? 1 : 2,
            audio is null ? -1 : int.Parse(audio.Groups["stream"].Value),
            TagLine().Matches(input)
                .DistinctBy(m => m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.TrimEnd(), StringComparer.OrdinalIgnoreCase))
        {
            HasMoreTracks = TrackLine().Matches(input).GroupBy(t => t.Groups["kind"].Value).Any(g => g.Key == "Subtitle" || g.Count() > 1),
        };
    }

    /// <summary>Runs FFmpeg until it finishes. Stops it if cancelled or when <paramref name="watch"/> returns false.</summary>
    /// <param name="watch">Gets the time reached and the bytes written so far.</param>
    public static (bool Worked, string Text) Run(
        IEnumerable<string> arguments, CancellationToken cancel, Func<TimeSpan, long, bool>? watch = null)
    {
        var (code, text) = Launch(arguments, cancel, watch);
        return (code == 0, text);
    }

    private static (int ExitCode, string Text) Launch(
        IEnumerable<string> arguments, CancellationToken cancel, Func<TimeSpan, long, bool>? watch = null)
    {
        cancel.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        void Stop()
        {
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException)
            {
                // It just finished by itself.
            }
        }

        using var registration = cancel.Register(Stop);
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal; // Keeps the PC usable meanwhile.
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        var text = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var reached = TimeSpan.Zero;
        long written = 0;
        while (process.StandardOutput.ReadLine() is { } line)
        {
            var parts = line.Split('=', 2);
            if (parts.Length != 2)
                continue;
            if (parts[0] == "out_time_us" && long.TryParse(parts[1], out var microseconds))
                reached = TimeSpan.FromMicroseconds(Math.Max(0, microseconds));
            else if (parts[0] == "total_size" && long.TryParse(parts[1], out var size))
                written = size;
            else if (parts[0] == "progress" && watch is not null && !watch(reached, written))
                Stop();
        }
        process.WaitForExit();
        cancel.ThrowIfCancellationRequested();
        return (process.ExitCode, text.GetAwaiter().GetResult());
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^Input #0, (.+), from '", RegexOptions.Multiline)]
    private static partial Regex InputLine();

    [GeneratedRegex(@"^  Duration: (\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Multiline)]
    private static partial Regex DurationLine();

    // Tracks that belong together are listed further to the right, under a name for the group. iPhones
    // make such groups, because small extra tracks say things about the picture.
    // The picture on a music file's cover is not a video.
    [GeneratedRegex(@"^ +Stream #0:(?<stream>\d+).*?: Video: (?<codec>\w+).*?, (?<pixels>[a-z]\w*)(?:\(.*?\))?, (?<w>\d+)x(?<h>\d+)(?!.*\(attached pic\)).*$", RegexOptions.Multiline)]
    private static partial Regex VideoLine();

    [GeneratedRegex(@"^ +Stream #0:(?<stream>\d+).*?: Audio: (?<codec>\w+).*?, (?<rate>\d+) Hz, (?<layout>[\w.]+)", RegexOptions.Multiline)]
    private static partial Regex AudioLine();

    [GeneratedRegex(@": Video: (?:mjpeg|png)\b.*\(attached pic\)")]
    private static partial Regex CoverLine();

    [GeneratedRegex(@"^ +Stream #0:\d+.*?: (?<kind>Video|Audio|Subtitle): (?!none|apple_apac)(?!.*\(attached pic\))", RegexOptions.Multiline)]
    private static partial Regex TrackLine();

    [GeneratedRegex(@"SAR (\d+):(\d+)")]
    private static partial Regex PixelShape();

    [GeneratedRegex(@"([\d.]+) fps")]
    private static partial Regex Frames();

    [GeneratedRegex(@"rotation of (-?[\d.]+) degrees")]
    private static partial Regex Rotation();

    [GeneratedRegex(@"^ {4,8}([^\s:][^:]*?)\s*: (.*)$", RegexOptions.Multiline)]
    private static partial Regex TagLine();
}
