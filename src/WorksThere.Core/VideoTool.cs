using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorksThere.Core;

/// <summary>What FFmpeg says about a video. Width and height are as the video looks, after turning.</summary>
/// <param name="Containers">FFmpeg's names for the kind of file, such as "mov,mp4,m4a".</param>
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
    IReadOnlyDictionary<string, string> Tags)
{
    /// <summary>FFmpeg filters that give the picture another shape first, or nothing.</summary>
    public string Reshape { get; init; } = "";
}

/// <summary>Runs the FFmpeg program that comes with WorksThere.</summary>
internal static partial class VideoTool
{
    // Only kinds of files WorksThere opens. Playlists could point FFmpeg at other files.
    private const string Containers = "mov,matroska,avi,asf,flv,mpeg,mpegts,gif";

    // Never the network, even if a file asks for it.
    private static readonly string[] Safety =
        ["-hide_banner", "-nostdin", "-protocol_whitelist", "file,pipe", "-format_whitelist", Containers];

    /// <summary>
    /// The program's full path. It is never searched for, so another program with the
    /// same name can't take its place.
    /// </summary>
    public static string Program { get; set; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");

    public static string[] Input(string path) => [.. Safety, "-i", "file:" + Path.GetFullPath(path)];

    /// <summary>Reads the details of a video, or returns null if it isn't one.</summary>
    public static VideoInfo? Read(string path, CancellationToken cancel)
    {
        // Copying nothing makes FFmpeg describe the file without converting it.
        var (_, text) = Run([.. Input(path), "-map", "0:V:0", "-c", "copy", "-t", "0", "-f", "null", "-"], cancel);
        var input = text.Split("Output #0")[0];
        var kind = InputLine().Match(input);
        if (!kind.Success || VideoLine().Match(input) is not { Success: true } video)
            return null;

        var (width, height) = (uint.Parse(video.Groups["w"].Value), uint.Parse(video.Groups["h"].Value));
        if (width == 0 || height == 0)
            return null;
        if (PixelShape().Match(video.Value) is { Success: true } shape && shape.Groups[2].Value != "0")
            width = (uint)Math.Max(1, Math.Round(width * double.Parse(shape.Groups[1].Value) / double.Parse(shape.Groups[2].Value)));
        if (Rotation().Match(input[video.Index..]) is { Success: true } turn
            && Math.Abs(Math.Round(Number(turn.Groups[1].Value) / 90)) % 2 == 1)
            (width, height) = (height, width);

        var duration = DurationLine().Match(input) is { Success: true } time
            ? TimeSpan.FromSeconds(int.Parse(time.Groups[1].Value) * 3600 + int.Parse(time.Groups[2].Value) * 60 + Number(time.Groups[3].Value))
            : TimeSpan.Zero;
        var frames = Frames().Match(video.Value) is { Success: true } rate ? Number(rate.Groups[1].Value) : 30;

        return new(
            kind.Groups[1].Value,
            duration,
            video.Groups["codec"].Value,
            video.Groups["pixels"].Value,
            width,
            height,
            frames is > 0 and < 1000 ? frames : 30,
            video.Value.Contains("smpte2084") || video.Value.Contains("arib-std-b67"),
            AudioLine().Match(input) is { Success: true } audio ? audio.Groups[1].Value : null,
            TagLine().Matches(input)
                .DistinctBy(m => m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.TrimEnd(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Runs FFmpeg until it finishes. Stops it if cancelled or when <paramref name="watch"/> returns false.</summary>
    /// <param name="watch">Gets the time reached and the bytes written so far.</param>
    public static (bool Worked, string Text) Run(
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
        return (process.ExitCode == 0, text.GetAwaiter().GetResult());
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^Input #0, (.+), from '", RegexOptions.Multiline)]
    private static partial Regex InputLine();

    [GeneratedRegex(@"^  Duration: (\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Multiline)]
    private static partial Regex DurationLine();

    // The picture on a music file's cover is not a video.
    [GeneratedRegex(@"^  Stream #0:\d+.*?: Video: (?<codec>\w+).*?, (?<pixels>[a-z]\w*)(?:\(.*?\))?, (?<w>\d+)x(?<h>\d+)(?!.*\(attached pic\)).*$", RegexOptions.Multiline)]
    private static partial Regex VideoLine();

    [GeneratedRegex(@"^  Stream #0:\d+.*?: Audio: (\w+)", RegexOptions.Multiline)]
    private static partial Regex AudioLine();

    [GeneratedRegex(@"SAR (\d+):(\d+)")]
    private static partial Regex PixelShape();

    [GeneratedRegex(@"([\d.]+) fps")]
    private static partial Regex Frames();

    [GeneratedRegex(@"rotation of (-?[\d.]+) degrees")]
    private static partial Regex Rotation();

    [GeneratedRegex(@"^ {4,6}([^\s:][^:]*?)\s*: (.*)$", RegexOptions.Multiline)]
    private static partial Regex TagLine();
}
