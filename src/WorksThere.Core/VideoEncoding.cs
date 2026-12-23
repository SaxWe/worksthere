namespace WorksThere.Core;

/// <summary>How a video's picture is stored.</summary>
public enum VideoEncoding
{
    H264,
    H265,
    Av1,
    Vp9,
}

/// <summary>What each encoding needs from FFmpeg, and where it can be used.</summary>
public static class VideoEncodings
{
    /// <summary>The encodings that work in a kind of file, the usual one first.</summary>
    public static IReadOnlyList<VideoEncoding> For(VideoFormat format) => format switch
    {
        VideoFormat.Mp4 or VideoFormat.Mkv => [VideoEncoding.H264, VideoEncoding.H265, VideoEncoding.Av1],
        VideoFormat.Mov => [VideoEncoding.H264, VideoEncoding.H265], // Apple's players don't open AV1 in a MOV.
        VideoFormat.WebM => [VideoEncoding.Vp9, VideoEncoding.Av1],
        _ => [],
    };

    /// <summary>The picked encoding, or the usual one if this kind of file can't have it.</summary>
    internal static VideoEncoding Pick(VideoFormat format, VideoEncoding? picked) =>
        For(format) is { Count: > 0 } possible
            ? picked is { } wanted && possible.Contains(wanted) ? wanted : possible[0]
            : VideoEncoding.H264;

    /// <summary>FFmpeg's name for videos that already have it.</summary>
    internal static string CodecName(this VideoEncoding encoding) => encoding switch
    {
        VideoEncoding.H265 => "hevc",
        VideoEncoding.Av1 => "av1",
        VideoEncoding.Vp9 => "vp9",
        _ => "h264",
    };

    // AV1 and VP9 can be many times slower. These speeds lose a few percent in size.
    internal static string[] Encoder(this VideoEncoding encoding) => encoding switch
    {
        VideoEncoding.H265 => ["-c:v", "libx265", "-preset", "medium", "-x265-params", "log-level=error"],
        VideoEncoding.Av1 => ["-c:v", "libaom-av1", "-cpu-used", "6", "-row-mt", "1"],
        VideoEncoding.Vp9 => ["-c:v", "libvpx-vp9", "-cpu-used", "3", "-row-mt", "1"],
        _ => ["-c:v", "libx264", "-preset", "medium"],
    };

    /// <summary>The setting that keeps a steady quality. Lower numbers look better.</summary>
    private static int Crf(VideoEncoding encoding, PhotoQuality quality)
    {
        int[] numbers = encoding switch // From Low to Highest.
        {
            VideoEncoding.H265 => [32, 28, 23, 20],
            VideoEncoding.Av1 => [44, 36, 28, 20],
            VideoEncoding.Vp9 => [42, 36, 29, 22],
            _ => [30, 25, 20, 17],
        };
        return numbers[(int)quality];
    }

    internal static string[] Quality(this VideoEncoding encoding, PhotoQuality quality)
    {
        string[] steady = ["-crf", Crf(encoding, quality).ToString(System.Globalization.CultureInfo.InvariantCulture)];
        return encoding is VideoEncoding.Av1 or VideoEncoding.Vp9 ? [.. steady, "-b:v", "0"] : steady;
    }

    /// <summary>How much data a quality needs compared with High. This many steps double or halve it.</summary>
    internal static double SizeFactor(this VideoEncoding encoding, PhotoQuality quality) => Math.Pow(
        2, (Crf(encoding, PhotoQuality.High) - Crf(encoding, quality)) / (encoding is VideoEncoding.Av1 or VideoEncoding.Vp9 ? 9.0 : 6.0));
}
